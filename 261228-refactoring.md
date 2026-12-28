# 🚀 성능 최적화 패치 노트: `SteadyEnvironmentEffects` 및 셀 온도 조회(Hot Path) 경량화

## 1. 병목 원인 진단
* **현상:** 60틱 주기의 백그라운드 비동기 시뮬레이션(`AsyncSimulationTick`)은 가볍게 동작하나, 메인 스레드 프로파일러에서 `SteadyEnvironmentEffects.DoCellSteadyEffects`가 약 **0.5ms (전체 프레임의 ~5%)**를 점유함.
* **근본 원인:**
  * 바닐라의 `DoCellSteadyEffects`는 **"방(Room) 단위 캐시 온도"**를 전제로 매 틱 수백 개의 셀을 순회함 (`O(Rooms)` 기대).
  * 현재 Transpiler 패치로 인해 매 셀 검사마다 `TemperatureGrid.GetTemperature(cell)`가 **동기식(`O(Cells)`)**으로 호출되며, 매 호출 시마다 좌표 변환·분기문·실외 온도 오프셋 합산·잠금/캐시 조회 오버헤드가 누적됨.

---

## 2. 핵심 해결 전략: 조회 시점 연산 제거 (Pre-baked Flat Array)
> **"60틱마다 도는 백그라운드 워커가 모든 연산을 미리 끝내놓고(Bake), 매 틱 호출되는 메인 스레드 Getter는 단순 배열 인덱싱 한 줄만 수행한다."**

### ① 백그라운드 시뮬레이션 끝단에서 최종 온도 배열 확정 (`Bake`)
* `AsyncSimulationTick` 완료 시점에 실외 기온 오프셋, 열원 효과, 확산 결과가 모두 반영된 **최종 유효 온도 배열(`float[] _bakedCellTemperatures`)**을 별도로 갱신.
* 더블 버퍼링(`_currentIndex`) 전환 시점에 읽기 전용으로 안전하게 스왑(Swap)하여 메인 스레드 조회 시 락(`_dataLock`) 없이 접근 가능하도록 구성.

### ② Hot Path 조회 메서드(`GetTemperature`) 무분기·인라이닝 처리
* `GetTemperature`, `GetDirectAirTemperature` 등 매 틱 수천 번 호출되는 메서드에서 `if` 분기(실외 여부, 환풍구 여부 등) 및 추가 연산 제거.
* `[MethodImpl(MethodImplOptions.AggressiveInlining)]` 적용.

```csharp
// 목표 구조 (예시)
[MethodImpl(MethodImplOptions.AggressiveInlining)]
public float GetTemperature(IntVec3 cell)
{
    // 경계 체크가 이미 보장된 내부 Hot Path의 경우 단순 1차원 배열 접근만 수행
    return _bakedCellTemperatures[(cell.z * _mapSizeX) + cell.x];
}
```

### ③ 실외 기온 변화(`OutdoorTemp`) 실시간 보정이 필요한 경우 (선택)
* 60틱 사이에 변하는 바닐라 `OutdoorTemp`를 즉각 반영해야 한다면, 셀마다 실외 판별 분기를 태우지 말고 **15틱(또는 10틱) 주기의 가벼운 오프셋 델타(`_outdoorTempDelta`)**를 유지하거나, 실외 셀 전용 인덱스/비트마스크로 분기 비용을 최소화할 것.

---

## 3. 내일 아침 작업 체크리스트
- [ ] `TemperatureGrid.Query` 내 `GetTemperature` / `GetDirectAirTemperature` 호출 경로에서 매 틱 반복되는 분기문 및 연산 식별
- [ ] `AsyncSimulationTick` 마지막 단계에서 `_bakedCellTemperatures` 사전 계산 및 더블 버퍼 스왑 로직 추가
- [ ] Hot Path Getter에 `[MethodImpl(MethodImplOptions.AggressiveInlining)]` 적용 및 불필요한 잠금/캐시 조회 제거
- [ ] `SteadyEnvironmentEffects.DoCellSteadyEffects` Transpiler가 가장 가벼운 직통 메서드(인덱스 기반 또는 `AggressiveInlining` 적용 메서드)를 호출하도록 연결 확인
- [ ] 인게임 프로파일러(Dubs Performance Analyzer)로 `DoCellSteadyEffects` 소요 시간 변화 측정 (`0.5ms` → `0.05ms` 이하 목표)
