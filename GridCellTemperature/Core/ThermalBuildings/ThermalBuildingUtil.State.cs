using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Boolean state checks used to decide whether a building currently participates in
	// regulated thermal exchange: door open/closed, vacuum passage active, vent switched on,
	// thermal source producing heat/cold, and generic powered-and-on checks.
	// [KR] 건물이 현재 조절된 열 교환에 참여하는지 판단하는 불리언 상태 검사들입니다:
	// 문 개폐, 진공 통로 활성화, 환풍구 켜짐 여부, 열원의 냉난방 작동 여부, 그리고
	// 일반적인 전력 켜짐 여부 검사를 포함합니다.
	public static partial class ThermalBuildingUtil
	{
		/// <summary>
		/// Regulated = closed door, active vent, powered vacuum passage, permanent barrier, etc.
		/// Unregulated cells use global air (pass-through) or wall (block) coefficients.
		/// </summary>
		public static bool IsRegulatedThermalState(Building building, ThermalBuildingRole role)
		{
			if (!building.Spawned)
			{
				return false;
			}

			return role switch
			{
				ThermalBuildingRole.Door => building is Building_Door door && !door.Open,
				ThermalBuildingRole.VacuumPassable => IsVacuumPassableActive(building),
				ThermalBuildingRole.VacuumBarrier => false,
				ThermalBuildingRole.Ventilation or ThermalBuildingRole.OverWallThermal => IsVentilationActive(building),
				ThermalBuildingRole.ThermalBarrier
					or ThermalBuildingRole.ImpassableBuilding
					or ThermalBuildingRole.PassableBuilding => true,
				_ => false,
			};
		}

		public static bool IsVacuumPassableActive(Building building)
		{
			if (building is Building_Door door)
			{
				return door.Spawned && door.Open;
			}

			return IsPoweredAndOn(building);
		}

		public static bool IsVentilationActive(Building building)
		{
			if (!building.Spawned)
			{
				return false;
			}

			var flick = building.GetComp<CompFlickable>();
			if (flick != null && !flick.SwitchIsOn)
			{
				return false;
			}

			return true;
		}

		public static bool IsThermalSourceActive(Building building)
		{
			if (!building.Spawned)
			{
				return false;
			}

			var breakdown = building.GetComp<CompBreakdownable>();
			if (breakdown != null && breakdown.BrokenDown)
			{
				return false;
			}

			var flick = building.GetComp<CompFlickable>();
			if (flick != null && !flick.SwitchIsOn)
			{
				return false;
			}

			var power = building.GetComp<CompPowerTrader>();
			if (power != null && !power.PowerOn)
			{
				return false;
			}

			var refuel = building.GetComp<CompRefuelable>();
			if (refuel != null && !refuel.HasFuel)
			{
				return false;
			}

			return true;
		}

		private static bool IsPoweredAndOn(Building building)
		{
			var power = building.GetComp<CompPowerTrader>();
			if (power == null)
			{
				return building.Spawned;
			}

			return power.PowerOn;
		}
	}
}
