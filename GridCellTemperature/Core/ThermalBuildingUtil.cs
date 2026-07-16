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

			var grid = TemperatureGrid.GetTemperatureGrid(building.Map);
			if (grid == null)
			{
				return;
			}

			if (!ThermalBuildingResolver.TryResolveProfile(building, out var profile))
			{
				// This building doesn't participate (e.g. a plain wall). Another building may share
				// the cell (over-wall cooler), so recompute instead of blindly clearing.
				foreach (var cell in building.OccupiedRect())
				{
					RecomputeCell(building.Map, grid, cell);
				}

				return;
			}

			if (profile.Role == ThermalBuildingRole.Ventilation)
			{
				UpdateVentilationBuilding(building, grid);
				return;
			}

			foreach (var cell in building.OccupiedRect())
			{
				ApplyCell(building, profile, grid, cell);
			}
		}

		/// <summary>
		/// Vents connect rooms through the room-average pipeline; they do not write cell exchange coeffs.
		/// </summary>
		private static void UpdateVentilationBuilding(Building building, TemperatureGrid grid)
		{
			foreach (var cell in building.OccupiedRect())
			{
				grid.SetThermalExchange(cell, null);
			}

			if (building.Spawned && IsVentilationActive(building))
			{
				grid.RegisterVent(building);
			}
			else
			{
				grid.UnregisterVent(building);
			}
		}

		/// <summary>
		/// Rebuilds a single cell's thermal state from whatever thermal building currently occupies it.
		/// Prevents a co-located non-thermal edifice (wall) from wiping an over-wall cooler's cell.
		/// </summary>
		private static void RecomputeCell(Map map, TemperatureGrid grid, IntVec3 cell)
		{
			if (map != null)
			{
				var things = map.thingGrid.ThingsListAtFast(cell);
				for (var i = 0; i < things.Count; i++)
				{
					if (things[i] is not Building occupant || !occupant.Spawned)
					{
						continue;
					}

					if (!ThermalBuildingResolver.TryResolveProfile(occupant, out var occupantProfile))
					{
						continue;
					}

					if (occupantProfile.Role == ThermalBuildingRole.Ventilation)
					{
						continue;
					}

					ApplyCell(occupant, occupantProfile, grid, cell);
					return;
				}
			}

			grid.SetWallThermalCoeff(cell, null);
			grid.SetThermalExchange(cell, null);
		}

		private static void ApplyCell(Building building, ResolvedThermalProfile profile, TemperatureGrid grid, IntVec3 cell)
		{
			if (building is Building_VacBarrier)
			{
				ApplyVacBarrierCell(building, profile, grid, cell);
				return;
			}

			if (!building.Spawned || !IsRegulatedThermalState(building, profile.Role))
			{
				ClearThermalCell(grid, cell, profile.Role);
				return;
			}

			if (profile.UsesWallThermalCoeffs)
			{
				grid.SetWallThermalCoeff(cell, profile.ThermalExchangeCoeff);
				return;
			}

			grid.SetThermalExchange(cell, profile.ThermalExchangeCoeff);
		}

		/// <summary>
		/// Vac barriers are always open for pawns (FreePassage) but block vacuum/heat only while powered.
		/// Mirrors vanilla TempEqualizeRate: 0 when on, 14 when off.
		/// </summary>
		private static void ApplyVacBarrierCell(Building building, ResolvedThermalProfile profile, TemperatureGrid grid, IntVec3 cell)
		{
			var vacBarrier = (Building_VacBarrier)building;

			if (!vacBarrier.Spawned)
			{
				ClearVacBarrierCell(grid, cell);
				return;
			}

			if (vacBarrier.ExchangeVacuum)
			{
				grid.SetWallThermalCoeff(cell, null);
				grid.SetThermalExchange(cell, Settings.vacuumPassableExchangeCoeff.Value);
				return;
			}

			grid.SetThermalExchange(cell, null);
			grid.SetWallThermalCoeff(cell, profile.ThermalExchangeCoeff);
		}

		private static void ClearVacBarrierCell(TemperatureGrid grid, IntVec3 cell)
		{
			grid.SetWallThermalCoeff(cell, null);
			grid.SetThermalExchange(cell, null);
		}

		private static void ClearThermalCell(TemperatureGrid grid, IntVec3 cell, ThermalBuildingRole role)
		{
			if (role is ThermalBuildingRole.ThermalBarrier or ThermalBuildingRole.ImpassableBuilding)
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

		public static void UnregisterThermalSource(Building building, Map map = null)
		{
			map ??= building?.Map;
			TemperatureGrid.GetTemperatureGrid(map)?.UnregisterThermalSource(building);
		}

		public static void UnregisterVent(Building building, Map map = null)
		{
			map ??= building?.Map;
			TemperatureGrid.GetTemperatureGrid(map)?.UnregisterVent(building);
		}

		public static void RefreshAllBuildings(Map map)
		{
			if (map == null)
			{
				return;
			}

			foreach (var thing in map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial))
			{
				if (thing is not Building building)
				{
					continue;
				}

				UpdateBuilding(building);
				RegisterThermalSource(building);
			}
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

				var grid = TemperatureGrid.GetTemperatureGrid(building.Map);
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
			bool? outdoorA = null;
			bool? outdoorB = null;

			foreach (var cell in building.OccupiedRect())
			{
				var a = cell + facing;
				var b = cell - facing;
				if (outdoorA == null && a.InBounds(map) && a.GetEdifice(map) == null)
				{
					var room = a.GetRoom(map);
					outdoorA = room == null || room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;
				}

				if (outdoorB == null && b.InBounds(map) && b.GetEdifice(map) == null)
				{
					var room = b.GetRoom(map);
					outdoorB = room == null || room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;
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

		private static bool UsesWallFallbackWhenUnregulated(ThermalBuildingRole role) =>
			role is ThermalBuildingRole.VacuumPassable
				or ThermalBuildingRole.VacuumBarrier
				or ThermalBuildingRole.OverWallThermal;
	}

}
