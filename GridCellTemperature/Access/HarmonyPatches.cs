// Catalog of Harmony patch areas plus thin lifecycle entry points that those patches (and
// headless/simulation tests) call. Harmony still discovers patch classes by [HarmonyPatch]
// attributes under Access/Patches/; this file does not replace attribute discovery.
//
// Harmony 패치 영역 목록과, 해당 패치(및 헤드리스/시뮬레이션 테스트)가 호출하는 얇은 생명주기
// 진입점입니다. Harmony는 여전히 Access/Patches/의 [HarmonyPatch] 속성으로 패치 클래스를
// 찾으며, 이 파일이 속성 탐색을 대체하지는 않습니다.
//
// CellBoolDrawer overlay patches are intentionally omitted from this index (rendering-only).
// CellBoolDrawer 오버레이 패치는 렌더링 전용이므로 이 인덱스에서 의도적으로 제외합니다.

using System;
using GridCellTemperature.Core;
using Verse;

namespace GridCellTemperature.Access
{
	/// <summary>
	/// EN: Area map + compile-time anchors (<c>typeof</c>) for every non-overlay patch class, and
	/// callable lifecycle helpers used by <see cref="Map_ConstructComponents"/> etc. Simulation
	/// tests should call <see cref="TryRunScheduledSimulation"/> / <see cref="RunScheduledSimulation"/>
	/// (or <see cref="TemperatureGrid.RunTemperatureSimulation"/>) — not Harmony itself.
	/// KR: 오버레이를 제외한 모든 패치 클래스의 영역 지도·컴파일 타임 앵커(<c>typeof</c>)와,
	/// <see cref="Map_ConstructComponents"/> 등이 쓰는 호출 가능 생명주기 헬퍼입니다. 시뮬레이션
	/// 테스트는 Harmony가 아니라 <see cref="TryRunScheduledSimulation"/> /
	/// <see cref="RunScheduledSimulation"/>(또는 <see cref="TemperatureGrid.RunTemperatureSimulation"/>)을
	/// 호출해야 합니다.
	/// </summary>
	public static class HarmonyPatches
	{
		/// <summary>Default <see cref="World_WorldTick"/> cadence: every 60 game ticks, offset 17.</summary>
		public const int SimulationPeriodTicks = 60;

		/// <summary>Experimental alternatives exposed in mod settings. Heat moves less often, not farther.</summary>
		public const int SimulationPeriodTicksSlow = 120;

		public const int SimulationPeriodTicksSlower = 180;

		/// <summary>Phase offset applied with <see cref="SimulationPeriodTicks"/> on WorldTick.</summary>
		public const int SimulationTickOffset = 17;

		#region Callable lifecycle (tests + MapWorldLifecyclePatches)

		/// <summary>
		/// EN: Map.ConstructComponents — create the per-map <see cref="TemperatureGrid"/>.
		/// KR: Map.ConstructComponents — 맵별 <see cref="TemperatureGrid"/> 생성.
		/// </summary>
		public static void OnMapConstructed(Map map) => new TemperatureGrid(map);

		/// <summary>
		/// EN: Map.ExposeData — deep-scribe the grid with the map.
		/// KR: Map.ExposeData — 맵과 함께 그리드를 deep-scribe.
		/// </summary>
		public static void OnMapExposeData(Map map)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(map);
			if (grid == null)
			{
				return;
			}

			Scribe_Deep.Look(ref grid, "TemperatureGrid", map);
			TemperatureGrid.ExposeLogicalFloors(map);
		}

		/// <summary>
		/// EN: Map.FinalizeInit — seed temperatures and refresh thermal buildings.
		/// KR: Map.FinalizeInit — 온도 시딩 및 열 건물 레지스트리 갱신.
		/// </summary>
		public static void OnMapFinalizeInit(Map map)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(map);
			if (grid == null)
			{
				return;
			}

			if (LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				grid.FinalizeLogicalFloors();
			}
			else
			{
				grid.OnFinalizeInit();
			}

			ThermalBuildingUtil.RefreshAllBuildings(map);
		}

		/// <summary>
		/// EN: Map.Dispose — drop the grid from the static registry.
		/// KR: Map.Dispose — static 레지스트리에서 그리드 제거.
		/// </summary>
		public static void OnMapDisposed(Map map) => TemperatureGrid.DisposeMap(map.uniqueID);

		/// <summary>
		/// EN: World.WorldTick hook body — runs a simulation step on the same 60-tick cadence as
		/// the live game. Safe to call from tests that advance <c>Find.TickManager</c>.
		/// KR: World.WorldTick 훅 본문 — 실게임과 같은 60틱 주기로 시뮬레이션 한 스텝을 돌립니다.
		/// <c>Find.TickManager</c>를 진행시키는 테스트에서 호출해도 됩니다.
		/// </summary>
		/// <summary>
		/// 60, 120, or 180. Other saved values snap to the nearest experimental step.
		/// </summary>
		public static int ActiveSimulationPeriodTicks()
		{
			var value = GridCellTemperature.Settings.simulationPeriodTicks.Value;
			if (value >= 150)
			{
				return SimulationPeriodTicksSlower;
			}

			if (value >= 90)
			{
				return SimulationPeriodTicksSlow;
			}

			return SimulationPeriodTicks;
		}

		public static void OnWorldTick()
		{
			var period = ActiveSimulationPeriodTicks();
			var phase = Find.TickManager.TicksGame + SimulationTickOffset;
			if (phase % period != 0)
			{
				return;
			}

			// Once every 10 simulation steps, so 120/180 stay aligned with the grid update.
			if ((phase / period) % 10 == 0)
			{
				foreach (var grid in TemperatureGrid.temperatureGrids.Values)
				{
					ThermalBuildingUtil.RefreshAllBuildings(grid.Map);
				}
			}

			RunScheduledSimulation();
		}

		/// <summary>
		/// EN: Same gate as <see cref="OnWorldTick"/> but returns whether a step ran. Useful for
		/// assertions in simulation tests without requiring Harmony.
		/// KR: <see cref="OnWorldTick"/>과 같은 게이트이며, 스텝 실행 여부를 반환합니다. Harmony
		/// 없이 시뮬레이션 테스트에서 단언할 때 유용합니다.
		/// </summary>
		public static bool TryRunScheduledSimulation()
		{
			if ((Find.TickManager.TicksGame + SimulationTickOffset) % ActiveSimulationPeriodTicks() != 0)
			{
				return false;
			}

			RunScheduledSimulation();
			return true;
		}

		/// <summary>
		/// EN: Unconditionally runs one grid simulation tick for all registered maps (main-thread
		/// Pre + async worker phase). Prefer this in unit tests that do not model TickManager.
		/// KR: 등록된 모든 맵에 대해 그리드 시뮬레이션 틱을 무조건 한 번 실행합니다(메인 스레드
		/// Pre + 비동기 워커). TickManager를 모방하지 않는 단위 테스트에서는 이쪽을 쓰세요.
		/// </summary>
		public static void RunScheduledSimulation() => TemperatureGrid.RunTemperatureSimulation();

		#endregion

		#region Patch type anchors (compile-time + Go To Definition)

		/// <summary>Map/World lifecycle — <c>Access/Patches/MapWorldLifecyclePatches.cs</c>.</summary>
		public static class MapWorldLifecycle
		{
			public static readonly Type ConstructComponents = typeof(Map_ConstructComponents);
			public static readonly Type ExposeComponents = typeof(Map_ExposeComponents);
			public static readonly Type FinalizeInit = typeof(Map_FinalizeInit);
			public static readonly Type Dispose = typeof(Map_Dispose);
			public static readonly Type WorldTick = typeof(World_WorldTick);
		}

		/// <summary>
		/// GenTemperature reads/writes — <c>Access/Patches/GenTemperaturePatches.cs</c>.
		/// Next: <see cref="TemperatureAreas"/> Query/Heat.
		/// </summary>
		public static class GenTemperature
		{
			public static readonly Type TryGetTemperatureForCell = typeof(GenTemperature_TryGetTemperatureForCell);
			public static readonly Type TryGetDirectAirTemperatureForCell = typeof(GenTemperature_TryGetDirectAirTemperatureForCell);
			public static readonly Type PushHeat = typeof(GenTemperature_PushHeat);
			public static readonly Type EqualizeTemperaturesThroughBuilding = typeof(GenTemperature_EqualizeTemperaturesThroughBuilding);
		}

		/// <summary>
		/// Room averages — <c>Access/Patches/RoomTemperaturePatches.cs</c>.
		/// Next: <see cref="TemperatureAreas"/> Query/Rooms. May run on YaOpt workers.
		/// </summary>
		public static class RoomTemperature
		{
			public static readonly Type TemperatureGetter = typeof(Room_Temperature_Getter);
			public static readonly Type TemperatureSetter = typeof(Room_Temperature_Setter);
			public static readonly Type VacuumCacheAverage = typeof(TemperatureCache_TryGetAverageCachedRoomTemp);
			public static readonly Type EqualizeTemperature = typeof(RoomTempTracker_EqualizeTemperature);
		}

		/// <summary>
		/// MapTemperature overlay/tick — <c>Access/Patches/MapTemperaturePatches.cs</c>.
		/// Drawer swap lives here; CellBoolDrawer patch file is not indexed.
		/// </summary>
		public static class MapTemperature
		{
			public static readonly Type GetCellBool = typeof(MapTemperature_GetCellBool);
			public static readonly Type MapTemperatureTick = typeof(MapTemperature_MapTemperatureTick);
			public static readonly Type NotifyThingSpawned = typeof(MapTemperature_Notify_ThingSpawned);
			public static readonly Type DrawerGetter = typeof(MapTemperature_Drawer_Getter);
		}

		/// <summary>GlobalControls UI — <c>Access/Patches/GlobalControlsPatches.cs</c>.</summary>
		public static class GlobalControls
		{
			public static readonly Type TemperatureString = typeof(GlobalControls_TemperatureString);
			public static readonly Type DevTempLayout = typeof(GlobalControls_GlobalControlsOnGUI_DevTempLayout);
		}

		/// <summary>Cooler/Heater TickRare — <c>Access/Patches/HvacBuildingPatches.cs</c>.</summary>
		public static class HvacBuildings
		{
			public static readonly Type CoolerTickRare = typeof(Building_Cooler_TickRare);
			public static readonly Type HeaterTickRare = typeof(Building_Heater_TickRare);
		}

		/// <summary>
		/// Thermal registry — <c>Access/Patches/ThermalBuildingLifecyclePatches.cs</c>.
		/// Next: <see cref="ThermalBuildingAreas"/>.
		/// </summary>
		public static class ThermalBuildingLifecycle
		{
			public static readonly Type SpawnSetup = typeof(Building_SpawnSetup);
			public static readonly Type DeSpawn = typeof(Building_DeSpawn);
			public static readonly Type TickRare = typeof(ThingWithComps_TickRare_ThermalBuilding);
			public static readonly Type DoorOpen = typeof(Building_Door_DoorOpen);
			public static readonly Type DoorTryClose = typeof(Building_Door_DoorTryClose);
			public static readonly Type VacBarrierSignal = typeof(Building_VacBarrier_ReceiveCompSignal);
			public static readonly Type InspectString = typeof(ThingWithComps_GetInspectString_Thermal);
		}

		/// <summary>
		/// Steady environment / snow transpiler — <c>Access/Patches/SteadyEnvironmentEffectsPatches.cs</c>.
		/// Requires <c>[HarmonyBefore("YetAnotherOptimizer")]</c>.
		/// </summary>
		public static class SteadyEnvironment
		{
			public static readonly Type DoCellSteadyEffects = typeof(SteadyEnvironmentEffects_DoCellSteadyEffects);
		}

		#endregion
	}
}
