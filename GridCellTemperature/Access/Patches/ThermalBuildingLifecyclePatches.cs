// Harmony patches that keep the thermal-building registry (vents, walls, doors, thermal
// sources) in sync with the map: (re)registering on spawn/rare-tick/state-change, unregistering
// on despawn, and appending thermal debug info to the inspect string.
//
// 열원/통로 건물 레지스트리(환기구, 벽, 문, 열원)를 맵 상태와 동기화하는 Harmony 패치입니다.
// 스폰/희귀 틱/상태 변화 시 (재)등록하고, 디스폰 시 등록을 해제하며, 검사 문자열에 열 관련
// 디버그 정보를 덧붙입니다.

using GridCellTemperature.Core;
using RimWorld;
using HarmonyLib;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(Building), nameof(Building.SpawnSetup))]
	public static class Building_SpawnSetup
	{
		public static void Postfix(Building __instance)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
			ThermalBuildingUtil.RegisterThermalSource(__instance);
		}
	}

	[HarmonyPatch(typeof(Building), nameof(Building.DeSpawn))]
	public static class Building_DeSpawn
	{
		public static void Prefix(Building __instance, out Map __state)
		{
			__state = __instance.Map;
			ThermalBuildingUtil.ClearVacuumBoundaries(__instance);
		}

		public static void Postfix(Building __instance, DestroyMode mode, Map __state)
		{
			ThermalBuildingUtil.UnregisterThermalSource(__instance, __state);
			ThermalBuildingUtil.UnregisterVent(__instance, __state);
			ThermalBuildingUtil.ForgetAppliedThermalState(__instance, __state);
		}
	}

	[HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.TickRare))]
	public static class ThingWithComps_TickRare_ThermalBuilding
	{
		public static void Postfix(ThingWithComps __instance)
		{
			if (__instance is not Building building)
			{
				return;
			}

			if (!ThermalBuildingResolver.TryResolveProfile(building, out var profile)
			    || !ThermalBuildingResolver.NeedsPeriodicUpdate(building, profile))
			{
				return;
			}

			ThermalBuildingUtil.UpdateBuilding(building);
		}
	}

	[HarmonyPatch(typeof(Building_Door), "DoorOpen")]
	public static class Building_Door_DoorOpen
	{
		public static void Postfix(Building_Door __instance, int ticksToClose)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
		}
	}

	[HarmonyPatch(typeof(Building_Door), "DoorTryClose")]
	public static class Building_Door_DoorTryClose
	{
		public static void Postfix(Building_Door __instance, ref bool __result)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
		}
	}

	[HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.BroadcastCompSignal))]
	public static class ThingWithComps_BroadcastCompSignal_ThermalBuilding
	{
		public static void Postfix(ThingWithComps __instance, string signal)
		{
			if (signal != CompFlickable.FlickedOnSignal && signal != CompFlickable.FlickedOffSignal)
			{
				return;
			}

			if (__instance is Building building && building.Spawned)
			{
				ThermalBuildingUtil.UpdateBuilding(building);
			}
		}
	}

	[HarmonyPatch(typeof(Building_VacBarrier), "ReceiveCompSignal")]
	public static class Building_VacBarrier_ReceiveCompSignal
	{
		public static void Postfix(Building_VacBarrier __instance)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
		}
	}

	[HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.GetInspectString))]
	public static class ThingWithComps_GetInspectString_Thermal
	{
		public static void Postfix(ThingWithComps __instance, ref string __result)
		{
			if (__instance is not Building building)
			{
				return;
			}

			var info = ThermalBuildingUtil.GetInspectThermalInfo(building);
			if (info == null)
			{
				return;
			}

			__result = string.IsNullOrEmpty(__result) ? info : __result + "\n" + info;
		}
	}
}
