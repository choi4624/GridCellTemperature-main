using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Builds the inspect-panel string describing a thermal building's current exchange
	// behavior (heating/cooling rate, vac barrier state, vent link classification, or regulated
	// vs. default fallback coefficients).
	// [KR] 열 건물의 현재 교환 동작(냉난방 비율, 진공 차단막 상태, 환풍구 링크 분류, 또는
	// 조절 상태/기본 대체 계수)을 설명하는 검사창 문자열을 생성합니다.
	public static partial class ThermalBuildingUtil
	{
		public static string GetInspectThermalInfo(Building building)
		{
			var ext = building.def.GetModExtension<ThermalBuildingExtension>();
			if (ext?.role is ThermalBuildingRole.Heating or ThermalBuildingRole.Cooling)
			{
				return ext.role == ThermalBuildingRole.Heating
					? $"{"GridCellTemperature.ThermalHeating".Translate()}: {ext.heatingPerSecond:0.###}/s"
					: $"{"GridCellTemperature.ThermalCooling".Translate()}: {ext.coolingPerSecond:0.###}/s";
			}

			if (building is Building_VacBarrier vacBarrier && vacBarrier.Spawned)
			{
				if (vacBarrier.ExchangeVacuum)
				{
					return "GridCellTemperature.ThermalVacBarrierPassing".Translate(
						Settings.vacuumPassableExchangeCoeff.Value.ToString("0.###"));
				}

				if (!ThermalBuildingResolver.TryResolveProfile(building, out var vacProfile))
				{
					return null;
				}

				return "GridCellTemperature.ThermalVacBarrierBlocking".Translate(
					vacProfile.ThermalExchangeCoeff.ToString("0.###"));
			}

			if (!ThermalBuildingResolver.TryResolveProfile(building, out var profile))
			{
				return null;
			}

			if (profile.Role == ThermalBuildingRole.Ventilation)
			{
				if (!IsVentilationActive(building))
				{
					return "GridCellTemperature.ThermalVentInactive".Translate();
				}

				if (TemperatureGrid.GridForThing(building)?.IsThermostatClosed(building) == true)
				{
					return "GridCellTemperature.ThermalVentThermostatClosed".Translate();
				}

				// Logical Floors maps: the stored link can still say outdoors from the tick before
				// rooms were visible, so read the floor's rooms directly. Otherwise keep the original.
				// Logical Floors 맵에서는 방이 보이기 전 틱의 실외 판정이 저장돼 있을 수 있어 층의 방을 직접 읽습니다.
				// 그 외에는 기존 연결 정보를 그대로 씁니다.
				if (LogicalFloorsBridge.UsePerFloorTemperature(building.Map))
				{
					return ClassifyVentInspectFallback(building);
				}

				var grid = TemperatureGrid.GridForThing(building);
				var info = grid?.GetVentLinkInspectInfo(building);
				if (info != null)
				{
					return info;
				}

				// Links rebuild on the next sim tick; classify immediately for inspect.
				return ClassifyVentInspectFallback(building);
			}

			if (IsRegulatedThermalState(building, profile.Role))
			{
				return $"{"GridCellTemperature.ThermalRegulated".Translate()}: {profile.ThermalExchangeCoeff:0.###}";
			}

			return UsesWallFallbackWhenUnregulated(profile.Role)
				? "GridCellTemperature.ThermalDefaultWall".Translate(Settings.wallDiffusivity.Value.ToString("0.###"))
				: "GridCellTemperature.ThermalDefaultPass".Translate(Settings.airDiffusivity.Value.ToString("0.###"));
		}

		private static string ClassifyVentInspectFallback(Building building)
		{
			var map = building.Map;
			if (map == null)
			{
				return "GridCellTemperature.ThermalVentInactive".Translate();
			}

			var facing = building.Rotation.FacingCell;
			var floor = LogicalFloorsBridge.FloorOf(building);
			bool? outdoorA = null;
			bool? outdoorB = null;

			foreach (var cell in building.OccupiedRect())
			{
				var a = cell + facing;
				var b = cell - facing;
				if (outdoorA == null && a.InBounds(map) && !BlocksVentSide(map, floor, a))
				{
					outdoorA = IsOutdoorCell(map, floor, a);
				}

				if (outdoorB == null && b.InBounds(map) && !BlocksVentSide(map, floor, b))
				{
					outdoorB = IsOutdoorCell(map, floor, b);
				}
			}

			if (outdoorA == null || outdoorB == null)
			{
				return "GridCellTemperature.ThermalVentInactive".Translate();
			}

			if (outdoorA.Value && outdoorB.Value)
			{
				return "GridCellTemperature.ThermalVentOutdoorOutdoor".Translate();
			}

			if (outdoorA.Value || outdoorB.Value)
			{
				return "GridCellTemperature.ThermalVentIndoorOutdoor".Translate();
			}

			return "GridCellTemperature.ThermalVentIndoorMerge".Translate();
		}

		private static bool BlocksVentSide(Map map, int floor, IntVec3 cell)
		{
			using (LogicalFloorsBridge.Enter(map, floor))
			using (LogicalFloorsBridge.UseFloorFields(map, floor))
			{
				return cell.GetEdifice(map) != null;
			}
		}

		private static bool IsOutdoorCell(Map map, int floor, IntVec3 cell)
		{
			var room = LogicalFloorsBridge.RoomOnFloor(map, floor, cell);
			return room == null || room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;
		}

		private static bool UsesWallFallbackWhenUnregulated(ThermalBuildingRole role) =>
			role is ThermalBuildingRole.VacuumPassable
				or ThermalBuildingRole.VacuumBarrier
				or ThermalBuildingRole.OverWallThermal;
	}
}
