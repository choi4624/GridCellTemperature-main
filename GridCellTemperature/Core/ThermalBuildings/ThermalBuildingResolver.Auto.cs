using System;
using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Automatic thermal-role classification for buildings without an explicit
	// ThermalBuildingExtension, based on vanilla building properties (passability, fillage,
	// altitude layer, attachment flags) - covers vac barriers, doors, vents, walls, and
	// generic passable/impassable buildings.
	// [KR] 명시적인 ThermalBuildingExtension이 없는 건물에 대해, 바닐라 건물 속성(통행 가능
	// 여부, 채움 등급, 고도 레이어, 부착물 플래그)을 기반으로 열 역할을 자동으로 분류합니다.
	// 진공 차단막, 문, 환풍구, 벽, 그리고 일반 통행 가능/불가능 건물을 다룹니다.
	public static partial class ThermalBuildingResolver
	{
		/// <summary>
		/// [EN] Automatic fallback classifier used when a building has no explicit
		/// ThermalBuildingExtension. Walks through vanilla building types/properties (vac barrier,
		/// door, vent, vacuum-passable, wall, through-wall, impassable, passable) in priority order.
		/// [KR] 건물에 명시적인 ThermalBuildingExtension이 없을 때 사용되는 자동 대체 분류기입니다.
		/// 바닐라 건물 유형/속성(진공 차단막, 문, 환풍구, 진공 통행 가능, 벽, 벽 관통형,
		/// 통행 불가, 통행 가능)을 우선순위 순서로 검사합니다.
		/// </summary>
		private static bool TryResolveAutoProfile(Building building, out ResolvedThermalProfile profile)
		{
			profile = default;
			var def = building.def;

			if (building is Building_VacBarrier)
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.VacuumBarrier,
					Settings.wallMassDiffusivity.Value,
					fromExtension: false);
				return true;
			}

			if (building is Building_Door)
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.Door,
					Settings.doorExchangeCoeff.Value,
					fromExtension: false);
				return true;
			}

			if (IsVentLike(building))
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.Ventilation,
					ResolveExchangeCoeff(ThermalBuildingRole.Ventilation, null),
					fromExtension: false);
				return true;
			}

			if (IsVacuumPassableType(building))
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.VacuumPassable,
					Settings.vacuumPassableExchangeCoeff.Value,
					fromExtension: false);
				return true;
			}

			if (IsWallLike(def))
			{
				return false;
			}

			if (def.passability == Traversability.PassThroughOnly)
			{
				if (!IsThroughWallThermalBuilding(building))
				{
					return false;
				}

				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.OverWallThermal,
					ResolveExchangeCoeff(ThermalBuildingRole.OverWallThermal, null),
					fromExtension: false);
				return true;
			}

			if (def.passability == Traversability.Impassable)
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.ImpassableBuilding,
					Settings.impassableBuildingExchangeCoeff.Value,
					fromExtension: false);
				return true;
			}

			if (def.passability != Traversability.Impassable)
			{
				if (!IsThermallyRelevantPassable(def))
				{
					return false;
				}

				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.PassableBuilding,
					Settings.passableBuildingExchangeCoeff.Value,
					fromExtension: false);
				return true;
			}

			return false;
		}

		private static bool IsThermallyRelevantPassable(ThingDef def)
		{
			if (def.Fillage != FillCategory.None)
			{
				return true;
			}

			return def.size.Area > 1;
		}

		private static bool IsWallMountedAttachment(Building building)
		{
			var def = building.def;
			return def.building?.isAttachment == true
				|| def.altitudeLayer == AltitudeLayer.BuildingOnTop;
		}

		/// <summary>
		/// Vanilla vents, subclasses, PlaceWorker_Vent copies, and modded through-wall vents
		/// that keep the vent shape under their own class name.
		/// </summary>
		private static bool IsVentLike(Building building)
		{
			if (building is Building_Vent)
			{
				return true;
			}

			var def = building.def;
			if (def == null)
			{
				return false;
			}

			if (HasVentPlaceWorker(def))
			{
				return true;
			}

			if (def.passability != Traversability.Impassable
			    || !def.blockWind
			    || def.building?.canPlaceOverWall != true)
			{
				return false;
			}

			if (building is Building_Cooler || building.GetComp<CompTempControl>() != null)
			{
				return false;
			}

			return NameLooksLikeVent(def.defName) || NameLooksLikeVent(def.thingClass?.Name);
		}

		internal static bool HasVentPlaceWorker(ThingDef def)
		{
			var workers = def.placeWorkers;
			if (workers == null)
			{
				return false;
			}

			for (var i = 0; i < workers.Count; i++)
			{
				var worker = workers[i];
				if (worker != null && typeof(PlaceWorker_Vent).IsAssignableFrom(worker))
				{
					return true;
				}
			}

			return false;
		}

		private static bool NameLooksLikeVent(string name) =>
			!string.IsNullOrEmpty(name) && name.IndexOf("Vent", StringComparison.Ordinal) >= 0;

		/// <summary>
		/// Buildings that thermally bridge both sides of a wall tile (vents, coolers, over-wall variants).
		/// <c>canPlaceOverWall</c> alone is not enough: non-edifice overlays such as chemfuel wall lights
		/// sit on the wall and leave the wall as the seal. Treating them as bridges opens that cell
		/// at vent conductance while the light is switched on, so the cell cools toward outdoors.
		/// </summary>
		private static bool IsThroughWallThermalBuilding(Building building)
		{
			if (IsVentLike(building) || building is Building_Cooler)
			{
				return true;
			}

			var props = building.def.building;
			return props?.canPlaceOverWall == true && props.isEdifice;
		}

		public static bool IsBuildingOnTop(ThingDef def) =>
			def?.building != null && def.altitudeLayer == AltitudeLayer.BuildingOnTop;

		public static bool IsWallLike(ThingDef def)
		{
			if (def?.building == null)
			{
				return false;
			}

			return def.building.isEdifice
				&& def.Fillage == FillCategory.Full
				&& def.passability == Traversability.Impassable
				&& def.coversFloor;
		}

		private static bool IsVacuumPassableType(Building building) =>
			building.def.defName == "AnimalFlap";
	}
}
