using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Applies resolved thermal profiles to the temperature grid: writing per-cell exchange
	// coefficients for regular thermal buildings, wiring vents into the room-average pipeline, and
	// recomputing a cell's thermal state when the building occupying it changes.
	// [KR] 해석된 열 프로필을 온도 그리드에 적용합니다: 일반 열 건물의 셀별 교환 계수를 기록하고,
	// 환풍구를 방 평균 파이프라인에 연결하며, 셀을 점유한 건물이 바뀔 때 셀의 열 상태를
	// 다시 계산합니다.
	public static partial class ThermalBuildingUtil
	{
		/// <summary>
		/// [EN] Entry point called whenever a building's thermal-relevant state changes. Resolves
		/// the building's thermal profile and either routes it to the ventilation pipeline or
		/// writes its exchange coefficient to every occupied cell.
		/// [KR] 건물의 열 관련 상태가 바뀔 때마다 호출되는 진입점입니다. 건물의 열 프로필을
		/// 해석하여 환풍구 파이프라인으로 보내거나, 점유한 모든 셀에 교환 계수를 기록합니다.
		/// </summary>
		public static void UpdateBuilding(Building building)
		{
			if (building == null)
			{
				return;
			}

			var grid = TemperatureGrid.GridForThing(building);
			if (grid == null)
			{
				return;
			}

			var participates = ThermalBuildingResolver.TryResolveProfile(building, out var profile);
			if (!grid.MarkAppliedThermalState(building, participates, profile, ThermalApplyState(building, participates, profile)))
			{
				return;
			}

			if (!participates || profile.Role != ThermalBuildingRole.Ventilation)
			{
				grid.UnregisterVent(building);
			}

			if (!participates)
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

		private static byte ThermalApplyState(Building building, bool participates, ResolvedThermalProfile profile)
		{
			if (!participates || !building.Spawned)
			{
				return 0;
			}

			if (building is Building_VacBarrier vacBarrier)
			{
				return vacBarrier.ExchangeVacuum ? (byte)1 : (byte)0;
			}

			return IsRegulatedThermalState(building, profile.Role) ? (byte)1 : (byte)0;
		}

		/// <summary>
		/// Vents connect rooms through the room-average pipeline; they do not write cell exchange coeffs.
		/// </summary>
		private static void UpdateVentilationBuilding(Building building, TemperatureGrid grid)
		{
			// A door cell can belong to a room, so clearing its exchange would let heat
			// cross it as open air in addition to the vent link. Block that local path
			// and let the vent link carry the exchange, as it does for a wall vent.
			var cellExchange = ThermalBuildingResolver.IsVentilatingDoor(building) ? (float?)0f : null;
			var active = building.Spawned && IsVentilationActive(building);
			foreach (var cell in building.OccupiedRect())
			{
				grid.SetThermalExchange(cell, cellExchange);
				grid.SetVacuumBoundary(cell, active ? TemperatureGrid.VacuumBoundaryOpen : TemperatureGrid.VacuumBoundaryDefault);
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
			grid.SetVacuumBoundary(cell, TemperatureGrid.VacuumBoundaryDefault);
		}

		internal static void ClearVacuumBoundaries(Building building)
		{
			if (building?.Map == null || !ThermalBuildingResolver.TryResolveProfile(building, out _))
			{
				return;
			}

			var grid = TemperatureGrid.GridForThing(building);
			if (grid == null)
			{
				return;
			}

			foreach (var cell in building.OccupiedRect())
			{
				grid.SetVacuumBoundary(cell, TemperatureGrid.VacuumBoundaryDefault);
			}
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
				grid.SetVacuumBoundary(cell, profile.Role == ThermalBuildingRole.ThermalBarrier
					? TemperatureGrid.VacuumBoundarySealed
					: TemperatureGrid.VacuumBoundaryDefault);
				return;
			}

			grid.SetThermalExchange(cell, profile.ThermalExchangeCoeff);
			grid.SetVacuumBoundary(cell, profile.Role switch
			{
				ThermalBuildingRole.Door => TemperatureGrid.VacuumBoundarySealed,
				ThermalBuildingRole.VacuumPassable or ThermalBuildingRole.OverWallThermal => TemperatureGrid.VacuumBoundaryOpen,
				_ => TemperatureGrid.VacuumBoundaryDefault
			});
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
				grid.SetVacuumBoundary(cell, TemperatureGrid.VacuumBoundaryOpen);
				return;
			}

			grid.SetThermalExchange(cell, null);
			grid.SetWallThermalCoeff(cell, profile.ThermalExchangeCoeff);
			grid.SetVacuumBoundary(cell, TemperatureGrid.VacuumBoundarySealed);
		}

		private static void ClearVacBarrierCell(TemperatureGrid grid, IntVec3 cell)
		{
			grid.SetWallThermalCoeff(cell, null);
			grid.SetThermalExchange(cell, null);
			grid.SetVacuumBoundary(cell, TemperatureGrid.VacuumBoundaryDefault);
		}

		private static void ClearThermalCell(TemperatureGrid grid, IntVec3 cell, ThermalBuildingRole role)
		{
			grid.SetVacuumBoundary(cell, TemperatureGrid.VacuumBoundaryDefault);
			if (role is ThermalBuildingRole.ThermalBarrier or ThermalBuildingRole.ImpassableBuilding)
			{
				grid.SetWallThermalCoeff(cell, null);
				return;
			}

			grid.SetThermalExchange(cell, null);
		}
	}
}
