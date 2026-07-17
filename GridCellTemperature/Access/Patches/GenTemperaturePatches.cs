// Harmony patches for RimWorld.GenTemperature: routes vanilla cell-temperature reads/writes
// through the mod's TemperatureGrid, and disables the vanilla building-based equalization
// path (unused because this mod equalizes on a per-tile grid instead).
//
// RimWorld.GenTemperature에 대한 Harmony 패치입니다. 바닐라의 셀 온도 읽기/쓰기를
// 모드의 TemperatureGrid로 대신 처리하도록 우회하고, 건물 기반 온도 평준화 로직은
// (타일 기반 그리드에서 자체적으로 처리하므로) 사용하지 않도록 비활성화합니다.

using GridCellTemperature.Core;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(GenTemperature), "TryGetTemperatureForCell")]
	public static class GenTemperature_TryGetTemperatureForCell
	{
		public static bool Prefix(IntVec3 c, Map map, out float tempResult, ref bool __result)
		{
			tempResult = TemperatureGrid.GetTemperature(map, c);
			__result = true;
			return false;
		}
	}

	[HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.TryGetDirectAirTemperatureForCell))]
	public static class GenTemperature_TryGetDirectAirTemperatureForCell
	{
		public static bool Prefix(IntVec3 c, Map map, out float temperature, ref bool __result)
		{
			if (!c.InBounds(map))
			{
				temperature = 21f;
				__result = false;
				return false;
			}

			if (c.GetRoom(map) == null)
			{
				temperature = 21f;
				__result = false;
				return false;
			}

			if (TemperatureGrid.GetTemperatureGrid(map) == null)
			{
				temperature = 21f;
				return true;
			}

			temperature = TemperatureGrid.GetTemperature(map, c);
			__result = true;
			return false;
		}
	}

	[HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.PushHeat), new[] { typeof(IntVec3), typeof(Map), typeof(float) })]
	public static class GenTemperature_PushHeat
	{
		public static bool Prefix(IntVec3 c, Map map, float energy)
		{
			TemperatureGrid.PushHeat(map, c, energy);

			return false;
		}
	}

	[HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.EqualizeTemperaturesThroughBuilding))]
	public static class GenTemperature_EqualizeTemperaturesThroughBuilding
	{
		public static bool Prefix(Building b, float rate, bool twoWay)
		{
			// 타일 기반온도라 필요없는 함수
			// 쓸데없는 로직이 돌지 않게 하기 위해서 기존 로직 빼버린다
			return false;
		}
	}
}
