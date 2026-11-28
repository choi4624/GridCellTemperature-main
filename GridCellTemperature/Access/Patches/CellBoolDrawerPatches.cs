// Harmony patches for Verse.CellBoolDrawer that delegate update/mesh-regeneration work to the
// mod's TemperatureCellBoolDrawer subclass when applicable, leaving vanilla behaviour untouched
// for any other CellBoolDrawer instance.
//
// Verse.CellBoolDrawer에 대한 Harmony 패치입니다. 해당 인스턴스가 모드의
// TemperatureCellBoolDrawer 서브클래스인 경우 업데이트/메시 재생성 작업을 위임하고, 그 외의
// CellBoolDrawer 인스턴스에는 바닐라 동작을 그대로 둡니다.

using GridCellTemperature.Core;
using HarmonyLib;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(CellBoolDrawer), nameof(CellBoolDrawer.CellBoolDrawerUpdate))]
	public static class CellBoolDrawer_CellBoolDrawerUpdate
	{
		public static bool Prefix(CellBoolDrawer __instance)
		{
			var temperatureCellBoolDrawer = __instance as TemperatureCellBoolDrawer;
			if (temperatureCellBoolDrawer != null)
			{
				temperatureCellBoolDrawer.NoteViewFloor();
				temperatureCellBoolDrawer.TemperatureCellBoolDrawer_CellBoolDrawerUpdate();
			}

			return true;
		}
	}

	[HarmonyPatch(typeof(CellBoolDrawer), nameof(CellBoolDrawer.RegenerateMesh))]
	public static class CellBoolDrawer_RegenerateMesh
	{
		public static bool Prefix(CellBoolDrawer __instance)
		{
			var temperatureCellBoolDrawer = __instance as TemperatureCellBoolDrawer;
			if (temperatureCellBoolDrawer != null)
			{
				temperatureCellBoolDrawer.TemperatureCellBoolDrawer_RegenerateMesh();
				return false;
			}

			return true;
		}
	}
}
