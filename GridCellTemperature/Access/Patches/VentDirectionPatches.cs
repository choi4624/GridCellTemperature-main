// Harmony patches that draw the thermostat vent direction: the red cell is the side the thermostat
// regulates (Rotation.FacingCell), the blue cell is the opposite side. Shown while placing a vent
// and while a vent is selected, independent of whatever the vanilla PlaceWorker draws.
//
// 온도 조절 환풍구의 방향을 그리는 Harmony 패치입니다. 빨간 칸이 온도 조절 대상 쪽(Rotation.FacingCell),
// 파란 칸이 반대쪽입니다. 환풍구를 설치할 때와 선택했을 때 표시하며, 바닐라 PlaceWorker의 표시와는 무관합니다.

using System.Collections.Generic;
using GridCellTemperature.Core;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Access
{
	internal static class VentDirectionOverlay
	{
		private static readonly Color RegulatedColor = new Color(1f, 0.25f, 0.25f);
		private static readonly Color OppositeColor = new Color(0.3f, 0.5f, 1f);

		private static readonly List<IntVec3> RegulatedCells = new List<IntVec3>();
		private static readonly List<IntVec3> OppositeCells = new List<IntVec3>();

		private static readonly System.Reflection.FieldInfo PlacingRotField =
			AccessTools.Field(typeof(Designator_Place), "placingRot");

		private static bool _warnedMissingRot;

		public static Rot4 GetPlacingRot(Designator_Place designator)
		{
			if (PlacingRotField != null && PlacingRotField.GetValue(designator) is Rot4 rot)
			{
				return rot;
			}

			if (!_warnedMissingRot)
			{
				_warnedMissingRot = true;
				GridCellTemperature.Mod.Warning("Designator_Place.placingRot not found; vent direction preview assumes north.");
			}

			return Rot4.North;
		}

		public static void Draw(Map map, CellRect rect, Rot4 rot)
		{
			var facing = rot.FacingCell;
			RegulatedCells.Clear();
			OppositeCells.Clear();

			foreach (var cell in rect)
			{
				var regulated = cell + facing;
				var opposite = cell - facing;
				if (regulated.InBounds(map))
				{
					RegulatedCells.Add(regulated);
				}

				if (opposite.InBounds(map))
				{
					OppositeCells.Add(opposite);
				}
			}

			if (RegulatedCells.Count > 0)
			{
				GenDraw.DrawFieldEdges(RegulatedCells, RegulatedColor);
			}

			if (OppositeCells.Count > 0)
			{
				GenDraw.DrawFieldEdges(OppositeCells, OppositeColor);
			}
		}
	}

	/// <summary>
	/// [EN] Placement preview: draws the direction cells under the cursor while a vent is being placed.
	/// [KR] 설치 미리보기: 환풍구를 설치하는 동안 커서 아래에 방향 칸을 그립니다.
	/// </summary>
	[HarmonyPatch(typeof(Designator_Place), nameof(Designator_Place.SelectedUpdate))]
	public static class Designator_Place_SelectedUpdate_VentDirection
	{
		public static void Postfix(Designator_Place __instance)
		{
			if (__instance.PlacingDef is not ThingDef def || !ThermalBuildingUtil.DefShowsVentDirection(def))
			{
				return;
			}

			var map = Find.CurrentMap;
			if (map == null)
			{
				return;
			}

			var cell = UI.MouseCell();
			if (!cell.InBounds(map))
			{
				return;
			}

			var rot = VentDirectionOverlay.GetPlacingRot(__instance);
			VentDirectionOverlay.Draw(map, GenAdj.OccupiedRect(cell, rot, def.size), rot);
		}
	}

	/// <summary>
	/// [EN] Selection: draws the direction cells around a selected, already built vent.
	/// [KR] 선택: 이미 지어진 환풍구를 선택하면 주변에 방향 칸을 그립니다.
	/// </summary>
	[HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.DrawExtraSelectionOverlays))]
	public static class ThingWithComps_DrawExtraSelectionOverlays_VentDirection
	{
		public static void Postfix(ThingWithComps __instance)
		{
			if (__instance is not Building building || !building.Spawned)
			{
				return;
			}

			if (!ThermalBuildingUtil.DefShowsVentDirection(building.def))
			{
				return;
			}

			VentDirectionOverlay.Draw(building.Map, building.OccupiedRect(), building.Rotation);
		}
	}
}
