using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	public readonly struct ResolvedThermalProfile
	{
		public readonly ThermalBuildingRole Role;
		public readonly float ThermalExchangeCoeff;
		public readonly bool FromExtension;

		public ResolvedThermalProfile(ThermalBuildingRole role, float thermalExchangeCoeff, bool fromExtension)
		{
			Role = role;
			ThermalExchangeCoeff = thermalExchangeCoeff;
			FromExtension = fromExtension;
		}

		public bool UsesWallThermalCoeffs =>
			Role is ThermalBuildingRole.ThermalBarrier or ThermalBuildingRole.ImpassableBuilding;
	}

	public static class ThermalBuildingResolver
	{
		public static bool TryResolveProfile(Building building, out ResolvedThermalProfile profile)
		{
			profile = default;

			if (building?.def?.building == null)
			{
				return false;
			}

			var ext = building.def.GetModExtension<ThermalBuildingExtension>();
			if (ext != null)
			{
				if (ext.role is ThermalBuildingRole.Heating or ThermalBuildingRole.Cooling)
				{
					return false;
				}

				profile = new ResolvedThermalProfile(
					ext.role,
					ext.HasThermalExchangeCoeff
						? ext.thermalExchangeCoeff
						: GetDefaultCoeffForRole(ext.role),
					fromExtension: true);
				return true;
			}

			return TryResolveAutoProfile(building, out profile);
		}

		public static float GetDefaultCoeffForRole(ThermalBuildingRole role) =>
			role switch
			{
				ThermalBuildingRole.Door => Settings.doorExchangeCoeff.Value,
				ThermalBuildingRole.VacuumPassable => Settings.vacuumPassableExchangeCoeff.Value,
				ThermalBuildingRole.Ventilation
					or ThermalBuildingRole.OverWallThermal
					or ThermalBuildingRole.PassableBuilding => Settings.passableBuildingExchangeCoeff.Value,
				ThermalBuildingRole.ThermalBarrier => Settings.wallMassDiffusivity.Value,
				ThermalBuildingRole.ImpassableBuilding => Settings.impassableBuildingExchangeCoeff.Value,
				_ => Settings.airDiffusivity.Value,
			};

		private static bool TryResolveAutoProfile(Building building, out ResolvedThermalProfile profile)
		{
			profile = default;
			var def = building.def;

			if (building is Building_Door)
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.Door,
					Settings.doorExchangeCoeff.Value,
					fromExtension: false);
				return true;
			}

			if (building is Building_Vent)
			{
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.Ventilation,
					Settings.passableBuildingExchangeCoeff.Value,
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
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.OverWallThermal,
					Settings.passableBuildingExchangeCoeff.Value,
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
			if (def.building?.isAttachment == true)
			{
				return true;
			}

			if (def.Fillage != FillCategory.None)
			{
				return true;
			}

			return def.size.Area > 1;
		}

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

		private static bool IsVacuumPassableType(Building building)
		{
			if (building is Building_VacBarrier)
			{
				return true;
			}

			return building.def.defName == "AnimalFlap";
		}

		public static bool NeedsPeriodicUpdate(ResolvedThermalProfile profile) =>
			profile.Role is ThermalBuildingRole.Ventilation
				or ThermalBuildingRole.OverWallThermal
				or ThermalBuildingRole.VacuumPassable;
	}

}
