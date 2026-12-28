using System.Collections.Generic;
using System.Reflection;
using GridCellTemperature.Core;
using HarmonyLib;
using Verse;

namespace GridCellTemperature.Access
{
	// Invalidates stored cell environment state when the underlying map changes.
	// 맵의 상태가 바뀌면 저장된 셀 환경 상태를 무효화합니다.
	internal static class EnvironmentInvalidation
	{
		internal static readonly AccessTools.FieldRef<RegionDirtyer, Map> DirtyerMap =
			AccessTools.FieldRefAccess<RegionDirtyer, Map>("map");
		internal static readonly AccessTools.FieldRef<RegionGrid, Map> RegionMap =
			AccessTools.FieldRefAccess<RegionGrid, Map>("map");
		internal static readonly AccessTools.FieldRef<RoofGrid, Map> RoofMap =
			AccessTools.FieldRefAccess<RoofGrid, Map>("map");
		internal static readonly AccessTools.FieldRef<TerrainGrid, Map> TerrainMap =
			AccessTools.FieldRefAccess<TerrainGrid, Map>("map");

		internal static void TopologyChanged(Map map)
		{
			if (map == null)
			{
				TemperatureGrid.InvalidateAllEnvironments();
			}
			else
			{
				TemperatureGrid.InvalidateEnvironment(map);
			}
		}
	}

	[HarmonyPatch]
	internal static class RegionDirtyer_EnvironmentChanged
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(typeof(RegionDirtyer), "SetRegionDirty");
			yield return AccessTools.Method(typeof(RegionDirtyer), "SetAllDirty");
		}

		private static void Postfix(RegionDirtyer __instance) =>
			EnvironmentInvalidation.TopologyChanged(EnvironmentInvalidation.DirtyerMap(__instance));
	}

	[HarmonyPatch(typeof(RegionGrid), nameof(RegionGrid.SetRegionAt))]
	internal static class RegionGrid_EnvironmentChanged
	{
		private static void Postfix(RegionGrid __instance) =>
			EnvironmentInvalidation.TopologyChanged(EnvironmentInvalidation.RegionMap(__instance));
	}

	[HarmonyPatch(typeof(MapEvents), nameof(MapEvents.Notify_RegionsRoomsChanged))]
	internal static class MapEvents_EnvironmentRegionsChanged
	{
		private static void Prefix(MapEvents __instance) =>
			EnvironmentInvalidation.TopologyChanged(__instance.map);
	}

	[HarmonyPatch(typeof(Region), nameof(Region.District), MethodType.Setter)]
	internal static class Region_DistrictEnvironmentChanged
	{
		private static void Postfix(Region __instance) =>
			EnvironmentInvalidation.TopologyChanged(__instance.Map);
	}

	[HarmonyPatch(typeof(District), nameof(District.Room), MethodType.Setter)]
	internal static class District_RoomEnvironmentChanged
	{
		private static void Postfix(District __instance) =>
			EnvironmentInvalidation.TopologyChanged(__instance.Map);
	}

	[HarmonyPatch]
	internal static class Room_EnvironmentChanged
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(typeof(Room), nameof(Room.Notify_RoofChanged));
			yield return AccessTools.Method(typeof(Room), nameof(Room.Notify_RoomShapeChanged));
		}

		private static void Postfix(Room __instance) =>
			EnvironmentInvalidation.TopologyChanged(__instance.Map);
	}

	[HarmonyPatch]
	internal static class RoofGrid_EnvironmentChanged
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.SetRoof));
			yield return AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.RemoveRoofUnsafe));
			yield return AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.ExposeData));
		}

		private static void Postfix(RoofGrid __instance)
		{
			var map = EnvironmentInvalidation.RoofMap(__instance);
			EnvironmentInvalidation.TopologyChanged(map);
			TemperatureGrid.InvalidateDiffusion(map);
		}
	}

	[HarmonyPatch]
	internal static class TerrainGrid_CellEnvironmentChanged
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetTerrain));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetUnderTerrain));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveTopLayer));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetFoundation));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveFoundation));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetTempTerrain));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveTempTerrain));
		}

		private static void Postfix(TerrainGrid __instance, IntVec3 c) =>
			TemperatureGrid.InvalidateEnvironmentCell(EnvironmentInvalidation.TerrainMap(__instance), c);
	}

	[HarmonyPatch]
	internal static class TerrainGrid_EnvironmentReset
	{
		private static IEnumerable<MethodBase> TargetMethods()
		{
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.ResetGrids));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveGravshipTerrainUnsafe));
			yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.ExposeData));
		}

		private static void Postfix(TerrainGrid __instance) =>
			EnvironmentInvalidation.TopologyChanged(EnvironmentInvalidation.TerrainMap(__instance));
	}
}
