using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	public static class ThermalBuildingUtil
	{
		public static void UpdateBuilding(Building building)
		{
			if (building == null)
			{
				return;
			}

			var ext = building.def.GetModExtension<ThermalBuildingExtension>();
			if (ext == null)
			{
				return;
			}

			var grid = TemperatureGrid.GetTemperatureGrid(building.Map);
			if (grid == null)
			{
				return;
			}

			foreach (var cell in building.OccupiedRect())
			{
				ApplyCell(building, ext, grid, cell);
			}
		}

		private static void ApplyCell(Building building, ThermalBuildingExtension ext, TemperatureGrid grid, IntVec3 cell)
		{
			switch (ext.role)
			{
				case ThermalBuildingRole.Door:
					ApplyDoor(building as Building_Door, ext, grid, cell);
					break;
				case ThermalBuildingRole.VacuumPassable:
					ApplyVacuumPassable(building, ext, grid, cell);
					break;
				case ThermalBuildingRole.Ventilation:
				case ThermalBuildingRole.OverWallThermal:
					ApplyVentilation(building, ext, grid, cell);
					break;
				case ThermalBuildingRole.ThermalBarrier:
					ApplyThermalBarrier(building, ext, grid, cell);
					break;
			}
		}

		private static void ApplyDoor(Building_Door door, ThermalBuildingExtension ext, TemperatureGrid grid, IntVec3 cell)
		{
			if (door == null || !door.Spawned)
			{
				grid.SetThermalExchange(cell, null);
				return;
			}

			var coeff = door.Open ? ext.doorOpenExchangeCoeff : ext.ResolvedDoorClosedExchangeCoeff;
			grid.SetThermalExchange(cell, coeff);
		}

		private static void ApplyVacuumPassable(Building building, ThermalBuildingExtension ext, TemperatureGrid grid, IntVec3 cell)
		{
			if (!building.Spawned)
			{
				grid.SetThermalExchange(cell, null);
				return;
			}

			var coeff = IsVacuumPassableActive(building)
				? ext.vacuumPassableExchangeCoeff
				: ext.ResolvedVacuumPassableExchangeCoeffOff;
			grid.SetThermalExchange(cell, coeff);
		}

		private static void ApplyVentilation(Building building, ThermalBuildingExtension ext, TemperatureGrid grid, IntVec3 cell)
		{
			if (!building.Spawned || !IsVentilationActive(building))
			{
				grid.SetThermalExchange(cell, null);
				return;
			}

			grid.SetThermalExchange(cell, ext.thermalExchangeCoeff);
		}

		private static void ApplyThermalBarrier(Building building, ThermalBuildingExtension ext, TemperatureGrid grid, IntVec3 cell)
		{
			if (!building.Spawned)
			{
				grid.SetWallThermalCoeff(cell, null);
				return;
			}

			grid.SetWallThermalCoeff(cell, ext.wallThermalCoeff);
		}

		public static bool IsVacuumPassableActive(Building building)
		{
			if (building is Building_VacBarrier vacBarrier)
			{
				return vacBarrier.FreePassage;
			}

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

		public static void RegisterThermalSource(Building building)
		{
			var ext = building.def.GetModExtension<ThermalBuildingExtension>();
			if (ext == null)
			{
				return;
			}

			if (ext.role is ThermalBuildingRole.Heating or ThermalBuildingRole.Cooling)
			{
				if (building is Building_Heater or Building_Cooler)
				{
					return;
				}

				if (building.GetComp<CompHeatPusher>() != null)
				{
					return;
				}

				TemperatureGrid.GetTemperatureGrid(building.Map)?.RegisterThermalSource(building);
			}
		}

		public static void UnregisterThermalSource(Building building)
		{
			TemperatureGrid.GetTemperatureGrid(building.Map)?.UnregisterThermalSource(building);
		}

		public static void ApplyThermalSources(TemperatureGrid grid)
		{
			const float tickScalar = 4.1666665f;

			grid.PruneThermalSources();

			foreach (var building in grid.ThermalSources)
			{
				if (!building.Spawned)
				{
					continue;
				}

				var ext = building.def.GetModExtension<ThermalBuildingExtension>();
				if (ext == null || !IsThermalSourceActive(building))
				{
					continue;
				}

				switch (ext.role)
				{
					case ThermalBuildingRole.Heating when ext.heatingPerSecond > 0f:
						grid.PushHeat(building.Position, ext.heatingPerSecond * tickScalar);
						break;
					case ThermalBuildingRole.Cooling when ext.coolingPerSecond > 0f:
						grid.PushHeat(building.Position, -ext.coolingPerSecond * tickScalar);
						break;
				}
			}
		}

		public static string GetInspectThermalInfo(Building building)
		{
			var ext = building.def.GetModExtension<ThermalBuildingExtension>();
			if (ext == null)
			{
				return null;
			}

			switch (ext.role)
			{
				case ThermalBuildingRole.Door:
					if (building is Building_Door door)
					{
						return door.Open
							? $"{"GridCellTemperature.ThermalOpen".Translate()}: {ext.doorOpenExchangeCoeff:0.###}"
							: $"{"GridCellTemperature.ThermalClosed".Translate()}: {ext.ResolvedDoorClosedExchangeCoeff:0.###}";
					}
					break;
				case ThermalBuildingRole.VacuumPassable:
					return IsVacuumPassableActive(building)
						? $"{"GridCellTemperature.ThermalVacuumPassable".Translate()}: {ext.vacuumPassableExchangeCoeff:0.###}"
						: $"{"GridCellTemperature.ThermalVacuumPassableOff".Translate()}: {(ext.ResolvedVacuumPassableExchangeCoeffOff?.ToString("0.###") ?? "—")}";
				case ThermalBuildingRole.Ventilation:
				case ThermalBuildingRole.OverWallThermal:
					return IsVentilationActive(building)
						? $"{"GridCellTemperature.ThermalVentilation".Translate()}: {ext.thermalExchangeCoeff:0.###}"
						: "GridCellTemperature.ThermalVentilationOff".Translate();
				case ThermalBuildingRole.ThermalBarrier:
					return $"{"GridCellTemperature.ThermalBarrier".Translate()}: {ext.wallThermalCoeff:0.###}";
				case ThermalBuildingRole.Heating:
					return $"{"GridCellTemperature.ThermalHeating".Translate()}: {ext.heatingPerSecond:0.###}/s";
				case ThermalBuildingRole.Cooling:
					return $"{"GridCellTemperature.ThermalCooling".Translate()}: {ext.coolingPerSecond:0.###}/s";
			}

			return null;
		}
	}

}
