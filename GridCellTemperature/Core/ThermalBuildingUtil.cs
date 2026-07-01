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
			if (!building.Spawned || !IsRegulatedThermalState(building, ext) || !ext.HasThermalExchangeCoeff)
			{
				ClearThermalCell(grid, cell, ext.role);
				return;
			}

			if (ext.role == ThermalBuildingRole.ThermalBarrier)
			{
				grid.SetWallThermalCoeff(cell, ext.thermalExchangeCoeff);
				return;
			}

			grid.SetThermalExchange(cell, ext.thermalExchangeCoeff);
		}

		private static void ClearThermalCell(TemperatureGrid grid, IntVec3 cell, ThermalBuildingRole role)
		{
			if (role == ThermalBuildingRole.ThermalBarrier)
			{
				grid.SetWallThermalCoeff(cell, null);
				return;
			}

			grid.SetThermalExchange(cell, null);
		}

		/// <summary>
		/// Regulated = closed door, active vent, powered vacuum passage, permanent barrier, etc.
		/// Unregulated cells use global air (pass-through) or wall (block) coefficients.
		/// </summary>
		public static bool IsRegulatedThermalState(Building building, ThermalBuildingExtension ext)
		{
			if (!building.Spawned)
			{
				return false;
			}

			return ext.role switch
			{
				ThermalBuildingRole.Door => building is Building_Door door && !door.Open,
				ThermalBuildingRole.VacuumPassable => IsVacuumPassableActive(building),
				ThermalBuildingRole.Ventilation or ThermalBuildingRole.OverWallThermal => IsVentilationActive(building),
				ThermalBuildingRole.ThermalBarrier => true,
				_ => false,
			};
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

			if (ext.role is ThermalBuildingRole.Heating or ThermalBuildingRole.Cooling)
			{
				return ext.role == ThermalBuildingRole.Heating
					? $"{"GridCellTemperature.ThermalHeating".Translate()}: {ext.heatingPerSecond:0.###}/s"
					: $"{"GridCellTemperature.ThermalCooling".Translate()}: {ext.coolingPerSecond:0.###}/s";
			}

			if (!ext.HasThermalExchangeCoeff)
			{
				return null;
			}

			if (IsRegulatedThermalState(building, ext))
			{
				return $"{"GridCellTemperature.ThermalRegulated".Translate()}: {ext.thermalExchangeCoeff:0.###}";
			}

			return UsesWallFallbackWhenUnregulated(ext.role)
				? "GridCellTemperature.ThermalDefaultWall".Translate(Settings.wallDiffusivity.Value.ToString("0.###"))
				: "GridCellTemperature.ThermalDefaultPass".Translate(Settings.airDiffusivity.Value.ToString("0.###"));
		}

		private static bool UsesWallFallbackWhenUnregulated(ThermalBuildingRole role) =>
			role is ThermalBuildingRole.VacuumPassable
				or ThermalBuildingRole.Ventilation
				or ThermalBuildingRole.OverWallThermal;
	}

}
