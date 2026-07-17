# Grid Cell Temperature

RimWorld의 방 단위 온도 대신 맵의 각 셀에 온도를 저장하고, 셀 확산·벽·지붕·환풍구·열원 건물을
반영하여 주기적으로 계산하는 모드입니다.

이 문서는 코드를 처음 읽는 사람을 위한 런타임 지도입니다. 먼저 1단계 다이어그램으로 전체 흐름을
파악한 뒤, 2단계 다이어그램에서 실제 메서드 호출과 스레드 경계를 확인하는 것을 권장합니다.

## 코드 탐색 시작점

- `[GridCellTemperature/Access/HarmonyPatches.cs](GridCellTemperature/Access/HarmonyPatches.cs)`:
RimWorld/Harmony 진입점, 60틱 스케줄, 패치 영역 인덱스
- `[GridCellTemperature/Core/TemperatureAreas.cs](GridCellTemperature/Core/TemperatureAreas.cs)`:
셀 온도 상태·조회·시뮬레이션·확산 영역 인덱스
- `[GridCellTemperature/Core/ThermalBuildingAreas.cs](GridCellTemperature/Core/ThermalBuildingAreas.cs)`:
열 건물 해석·적용·등록 영역 인덱스
- `GridCellTemperature/Access/Patches/`: 실제 Harmony 패치
- `GridCellTemperature/Core/Temperature/`: `TemperatureGrid` partial 구현
- `GridCellTemperature/Core/ThermalBuildings/`: 열 건물 구현



## 1단계: 간략화된 전체 동작

게임 이벤트는 Harmony 계층으로 들어오고, Harmony 계층은 셀 온도 그리드와 열 건물 계층의 공개
진입점을 호출합니다. 온도 시뮬레이션은 60게임 틱마다 시작되며, 메인 스레드 준비 단계와
백그라운드 계산 단계로 나뉩니다.

```mermaid
sequenceDiagram
    autonumber

    box rgb(235, 245, 255) 게임 연동 영역
        actor Game as RimWorld
        participant Harmony as Harmony 진입점
    end

    box rgb(240, 250, 240) 메인 스레드 코어 영역
        participant Buildings as 열 건물 계층
        participant Grid as 셀 온도 그리드
    end

    box rgb(255, 240, 235) 백그라운드·멀티스레드 영역
        participant Workers as 셀·방 병렬 워커
    end

    box rgb(248, 240, 255) 조회·표시 영역
        participant UI as 온도 조회·오버레이
    end

    Game->>Harmony: 맵 생성·로드
    Harmony->>Grid: 그리드 생성·온도 복원
    Harmony->>Buildings: 맵의 열 건물 등록
    Buildings->>Grid: 벽·벤트·열원 상태 반영

    loop 60게임 틱마다
        Game->>Harmony: WorldTick
        Harmony->>Grid: 시뮬레이션 시작
        Grid->>Grid: 방·벤트·대기 쓰기 준비
        Grid->>Workers: 셀 확산·방 평균 계산
        Workers-->>Grid: 다음 온도 상태 완성
        Grid-->>UI: 온도 캐시·오버레이 갱신
    end

    Game->>Harmony: 셀·방 온도 조회 / 열 입력
    Harmony->>Grid: 그리드 조회 / PushHeat
    Grid-->>Game: 셀 온도 또는 방 평균 반환

    Game->>Harmony: 건물 상태 변경·맵 폐기
    Harmony->>Buildings: 건물 재평가·등록 해제
    Harmony->>Grid: 그리드 제거
```





### 핵심 경계

- **메인 스레드:** 맵/방 상태 스냅샷, 환풍구 링크 재구성, 대기 중인 쓰기 반영
- **백그라운드 Task:** 맵별 시뮬레이션 실행
- **병렬 워커:** 한 맵 안의 셀 확산과 병합 방 그룹 계산
- **쓰기 안전성:** 계산 중 들어온 `PushHeat`와 방 온도 쓰기는 대기 큐에 저장되어 다음 준비 단계에서 반영
- **YaOpt 호환성:** 방 온도 getter는 워커 스레드에서도 호출될 수 있으므로 조회 캐시와 잠금 경계를 유지



## 2단계: 메서드 수준 동작

아래는 현재 코드의 실제 호출 순서입니다. `RunTemperatureSimulation()`은 이전 계산이 끝나지 않았으면
이번 스텝을 건너뜁니다. 이후 각 맵의 `PreSimulationTick()`을 메인 스레드에서 먼저 실행하고,
하나의 `Task.Run` 안에서 등록된 맵을 순회합니다. 맵 사이를 별도 Task로 병렬화하지는 않으며,
각 맵 내부의 셀과 방 그룹 계산을 `Parallel.For` / `Parallel.ForEach`로 병렬화합니다.

다이어그램의 영역은 다음 책임을 뜻합니다.

1. **게임 연동:** RimWorld 이벤트를 모드의 호출 가능한 진입점으로 변환
2. **메인 스레드 오케스트레이션:** 실행 주기 보호, 맵 상태 스냅샷, 대기 쓰기 반영
3. **열 건물·환풍구 위상:** 열원 주입, 환풍구 연결과 병합 방 관계 구성
4. **백그라운드·병렬 계산:** 열 입력 반영, 셀 확산, 방 평균, 실외 저장소 계산
5. **결과 공개·표시:** 읽기 캐시 무효화와 오버레이 색상 갱신 예약

```mermaid
sequenceDiagram
    autonumber

    box rgb(235, 245, 255) ① 게임 연동 · Access
        actor World as World.WorldTick
        participant Patch as World_WorldTick.Postfix
        participant Entry as HarmonyPatches
    end

    box rgb(240, 250, 240) ② 메인 스레드 오케스트레이션 · Lifecycle / Simulation
        participant Life as RunTemperatureSimulation
        participant Pre as PreSimulationTick
    end

    box rgb(255, 250, 225) ③ 열 건물·환풍구 위상 · ThermalBuildings / Vents
        participant Thermal as ThermalBuildingUtil
        participant Vent as TemperatureGrid.Vents
    end

    box rgb(255, 235, 230) ④ 백그라운드 Task·병렬 워커 · Simulation / Diffusion / Rooms / Outdoor
        participant AsyncLife as AsyncTemperatureSimulation
        participant Async as AsyncSimulationTick
        participant Diffusion as TemperatureGrid.Diffusion
        participant Rooms as TemperatureGrid.Rooms
        participant Outdoor as TemperatureGrid.Outdoor
    end

    box rgb(248, 240, 255) ⑤ 결과 공개·표시 · Query / Drawer
        participant Query as TemperatureGrid.Query
        participant Drawer as TemperatureCellBoolDrawer
    end

    World->>Patch: Postfix(World)
    Patch->>Entry: OnWorldTick()
    Entry->>Entry: (TicksGame + 17) % 60 확인

    alt 실행 틱이 아님
        Entry-->>World: 반환
    else 실행 틱
        Entry->>Entry: RunScheduledSimulation()
        Entry->>Life: RunTemperatureSimulation()

        alt 이전 시뮬레이션 실행 중
            Life-->>World: 이번 스텝 건너뜀
        else 실행 가능
            Life->>Life: _isRunningSimulation = true

            loop 등록된 각 TemperatureGrid (메인 스레드)
                Life->>Pre: PreSimulationTick()
                Pre->>Pre: 방·실외 셀 소속 스냅샷
                Pre->>Vent: RebuildVentLinks()
                Vent->>Vent: TryBuildVentLink()
                Vent->>Vent: ClassifyEndpoint()
                Vent->>Vent: UnionRooms() / FindRoot()
                Pre->>Vent: ApplyOutdoorOutdoorVentTransfers()
                Pre->>Pre: _pushHeatWaitQueue 반영
                Pre->>Thermal: ApplyThermalSources(grid)
                Thermal->>Pre: grid.PushHeat(...)
                Pre->>Pre: _roomTemperaturesWaitQueue 반영
                Pre-->>Life: 준비 완료
            end

            Life-)AsyncLife: Task.Run(AsyncTemperatureSimulation)
            Note over AsyncLife,Outdoor: 빨간 박스 전체가 메인 스레드 밖에서 실행됨

            loop 등록된 각 TemperatureGrid (순차 호출)
                AsyncLife->>Async: AsyncSimulationTick()
                Async->>Async: _dataLock = true

                Async->>Async: Parallel.For(_pushHeatGrid)
                Note over Async: 워커들이 열 입력 배열을 병렬 반영
                Async->>Diffusion: Parallel.For → NextCellTemperature()
                Diffusion->>Diffusion: GetCellInfo() × 4방향

                Async->>Rooms: BuildVentMergedRoomGroups()
                Rooms->>Vent: FindRoot(roomId)

                Async->>Async: Parallel.ForEach(roomGroups)
                Async->>Async: 실외 누출·셀 온도 보정·방 평균 갱신
                Async->>Async: ventLeakedHeat 집계

                Async->>Async: _currentIndex 전환
                Async->>Outdoor: AbsorbOutdoorCellHeat(ventLeakedHeat)
                Outdoor->>Outdoor: 실외 셀 열 흡수·오프셋 복구
                Async->>Async: _dataLock = false
                Async->>Query: InvalidateRoomTemperatureReadCache()
                Async->>Drawer: MarkTemperatureAsDirty()
                Async-->>AsyncLife: Task.CompletedTask
            end

            AsyncLife->>AsyncLife: _isRunningSimulation = false
        end
    end
```





### 건물 상태가 그리드에 반영되는 경로

열 건물은 시뮬레이션과 별도의 게임 이벤트에서 등록됩니다. 생성·희귀 틱·문 개폐·진공 장벽 신호가
같은 `UpdateBuilding()` 진입점으로 모이고, 해석된 역할에 따라 환풍구 목록 또는 셀별 열교환 계수로
반영됩니다.

```mermaid
sequenceDiagram
    autonumber
    actor Game as RimWorld 건물 이벤트
    participant Patch as ThermalBuildingLifecyclePatches
    participant Util as ThermalBuildingUtil
    participant Resolver as ThermalBuildingResolver
    participant Grid as TemperatureGrid

    alt SpawnSetup
        Game->>Patch: Building.SpawnSetup
        Patch->>Util: UpdateBuilding(building)
        Patch->>Util: RegisterThermalSource(building)
    else TickRare / 문 개폐 / 진공 장벽 신호
        Game->>Patch: 상태 변경
        Patch->>Resolver: TryResolveProfile()
        Patch->>Resolver: NeedsPeriodicUpdate()
        Patch->>Util: UpdateBuilding(building)
    else DeSpawn
        Game->>Patch: Building.DeSpawn
        Patch->>Util: UnregisterThermalSource()
        Patch->>Util: UnregisterVent()
    end

    Util->>Grid: GetTemperatureGrid(map)
    Util->>Resolver: TryResolveProfile(building)

    alt 환풍구
        Util->>Util: UpdateVentilationBuilding()
        Util->>Grid: RegisterVent() / UnregisterVent()
    else 벽·문·열 건물
        loop OccupiedRect의 각 셀
            Util->>Util: ApplyCell()
            Util->>Grid: SetWallThermalCoeff() 또는 SetThermalExchange()
        end
    else 난방·냉방 열원
        Util->>Grid: RegisterThermalSource()
        Note over Util,Grid: 다음 PreSimulationTick에서 ApplyThermalSources → PushHeat
    end
```





## 온도 읽기와 쓰기

- `GenTemperature.TryGetTemperatureForCell` → `TemperatureGrid.GetTemperature`
- `GenTemperature.TryGetDirectAirTemperatureForCell` → 셀 온도 그리드
- `Room.Temperature.get` → `GetRoomAverageTemperature`
- `Room.Temperature.set` → 즉시 반영하거나 계산 중이면 대기 큐
- `GenTemperature.PushHeat` → 즉시 열 그리드에 반영하거나 계산 중이면 대기 큐
- `SteadyEnvironmentEffects.DoCellSteadyEffects` → Transpiler로 눈·융해 온도 입력을 셀 온도로 변경



## 테스트 진입점

Harmony 패치는 게임 이벤트를 코어 API에 연결하는 어댑터입니다. 테스트에서 Harmony 패치 자체가
게임 루프를 만들어 주지는 않습니다.

- 틱 주기까지 검증: `HarmonyPatches.TryRunScheduledSimulation()`
- 주기와 무관하게 한 스텝 실행: `HarmonyPatches.RunScheduledSimulation()`
- 코어 직접 실행: `TemperatureGrid.RunTemperatureSimulation()`
- 열 건물 반영: `ThermalBuildingUtil.UpdateBuilding(building)`
