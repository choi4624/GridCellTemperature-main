// Harmony patches around room-level temperature reads/writes: Room.Temperature routes through
// the grid's per-room average, TemperatureVacuumCache's cached lookup is overridden with the
// same average, and RoomTempTracker's vanilla equalization is disabled since it is not needed
// on a per-tile grid.
//
// 방 단위 온도 읽기/쓰기 관련 Harmony 패치입니다. Room.Temperature는 그리드의 방 평균 온도를
// 사용하도록 하고, TemperatureVacuumCache의 캐시된 조회값도 같은 평균값으로 덮어씁니다.
// RoomTempTracker의 바닐라 평준화는 타일 기반 그리드에서는 필요 없으므로 비활성화합니다.

using GridCellTemperature.Core;
using HarmonyLib;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(Room), nameof(Room.Temperature), MethodType.Getter)]
	public static class Room_Temperature_Getter
	{
		public static bool Prefix(Room __instance, ref float __result)
		{
			if (__instance.UsesOutdoorTemperature)
			{
				__result = __instance.Map.mapTemperature.OutdoorTemp;
				return false;
			}

			__result = TemperatureGrid.GetRoomAverageTemperature(__instance.Map, __instance.ID);
			return false;
		}
	}

	[HarmonyPatch(typeof(Room), nameof(Room.Temperature), MethodType.Setter)]
	public static class Room_Temperature_Setter
	{
		public static bool Prefix(Room __instance, float value)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(__instance.Map);
			if (grid == null)
			{
				return false;
			}

			grid.SetRoomAverageTemperature(__instance.ID, value);
			return false;
		}
	}

	[HarmonyPatch(typeof(TemperatureVacuumCache), nameof(TemperatureVacuumCache.TryGetAverageCachedRoomTempVacuum))]
	public static class TemperatureCache_TryGetAverageCachedRoomTemp
	{
		public static void Postfix(TemperatureVacuumCache __instance, Room r, ref float temperature, ref float vacuum, ref bool __result)
		{
			temperature = TemperatureGrid.GetRoomAverageTemperature(r.Map, r.ID);
		}
	}

	[HarmonyPatch(typeof(RoomTempTracker), nameof(RoomTempTracker.EqualizeTemperature))]
	public static class RoomTempTracker_EqualizeTemperature
	{
		public static bool Prefix(RoomTempTracker __instance)
		{
			// 타일 기반온도라 필요없는 함수
			// 쓸데없는 로직이 돌지 않게 하기 위해서 기존 로직 빼버린다
			return false;
		}
	}
}
