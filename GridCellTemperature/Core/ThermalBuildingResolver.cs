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
		/// <summary>Base exchange when a vent-like def has no XML thermalExchangeCoeff.</summary>
		private const float DefaultVentExchangeBase = 1f;

		public static bool TryResolveProfile(Building building, out ResolvedThermalProfile profile)
		{
			profile = default;

			if (building?.def?.building == null)
			{
				return false;
			}

			if (ShouldSkipThermalExchange(building))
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

				var role = NormalizeRole(building, ext.role);
				profile = new ResolvedThermalProfile(
					role,
					ResolveExchangeCoeff(role, ext),
					fromExtension: true);
				return true;
			}

			return TryResolveAutoProfile(building, out profile);
		}

		public static float GetDefaultCoeffForRole(ThermalBuildingRole role) =>
			role switch
			{
				ThermalBuildingRole.Door => Settings.doorExchangeCoeff.Value,
				ThermalBuildingRole.Ventilation => DefaultVentExchangeBase * Settings.ventExchangeCoeff.Value,
				ThermalBuildingRole.VacuumPassable => Settings.vacuumPassableExchangeCoeff.Value,
				ThermalBuildingRole.VacuumBarrier => Settings.wallMassDiffusivity.Value,
				ThermalBuildingRole.OverWallThermal => DefaultVentExchangeBase * Settings.ventExchangeCoeff.Value,
				ThermalBuildingRole.PassableBuilding => Settings.passableBuildingExchangeCoeff.Value,
				ThermalBuildingRole.ThermalBarrier => Settings.wallMassDiffusivity.Value,
				ThermalBuildingRole.ImpassableBuilding => Settings.impassableBuildingExchangeCoeff.Value,
				_ => Settings.airDiffusivity.Value,
			};

		/// <summary>
		/// XML thermalExchangeCoeff is the base value when set.
		/// Vent-like roles multiply that base by the vent exchange setting (default 1).
		/// </summary>
		private static float ResolveExchangeCoeff(ThermalBuildingRole role, ThermalBuildingExtension ext)
		{
			if (UsesVentExchangeMultiplier(role, ext))
			{
				var baseCoeff = ext?.HasThermalExchangeCoeff == true
					? ext.thermalExchangeCoeff
					: DefaultVentExchangeBase;
				return baseCoeff * Settings.ventExchangeCoeff.Value;
			}

			if (ext?.HasThermalExchangeCoeff == true)
			{
				return ext.thermalExchangeCoeff;
			}

			return GetDefaultCoeffForRole(role);
		}

		private static bool UsesVentExchangeMultiplier(ThermalBuildingRole role, ThermalBuildingExtension ext) =>
			role is ThermalBuildingRole.Ventilation
			|| (role is ThermalBuildingRole.OverWallThermal && !HasThermalSource(ext));

		private static bool HasThermalSource(ThermalBuildingExtension ext) =>
			ext != null && (ext.heatingPerSecond > 0f || ext.coolingPerSecond > 0f);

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

			if (building is Building_Vent)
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

		/// <summary>
		/// Wall-mounted decorations and side-only attachments must not override wall cells.
		/// Through-wall vents/coolers (vanilla or Replace Stuff) still participate.
		/// </summary>
		private static bool ShouldSkipThermalExchange(Building building) =>
			IsWallMountedAttachment(building) && !IsThroughWallThermalBuilding(building);

		private static bool IsWallMountedAttachment(Building building)
		{
			var def = building.def;
			return def.building?.isAttachment == true
				|| def.altitudeLayer == AltitudeLayer.BuildingOnTop;
		}

		/// <summary>
		/// Buildings that thermally bridge both sides of a wall tile (vents, coolers, over-wall variants).
		/// </summary>
		private static bool IsThroughWallThermalBuilding(Building building)
		{
			if (building is Building_Vent or Building_Cooler)
			{
				return true;
			}

			return building.def.building?.canPlaceOverWall == true;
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

		private static ThermalBuildingRole NormalizeRole(Building building, ThermalBuildingRole role)
		{
			if (building is Building_VacBarrier
			    && role is ThermalBuildingRole.VacuumPassable or ThermalBuildingRole.Door)
			{
				return ThermalBuildingRole.VacuumBarrier;
			}

			return role;
		}

		public static bool RoleUsesSettingsExchangeCoeff(ThermalBuildingRole role) =>
			role is ThermalBuildingRole.Ventilation
				or ThermalBuildingRole.ImpassableBuilding
				or ThermalBuildingRole.PassableBuilding
				or ThermalBuildingRole.VacuumPassable
				or ThermalBuildingRole.Door
				or ThermalBuildingRole.VacuumBarrier;

		public static bool NeedsPeriodicUpdate(Building building, ResolvedThermalProfile profile) =>
			building is Building_VacBarrier
			|| profile.Role is ThermalBuildingRole.Ventilation
				or ThermalBuildingRole.OverWallThermal
				or ThermalBuildingRole.VacuumPassable;
	}

}
