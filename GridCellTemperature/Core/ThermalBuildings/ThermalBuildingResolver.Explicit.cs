using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Resolves thermal profiles for buildings that either carry an explicit
	// ThermalBuildingExtension (XML-defined role/coeff) or need role-based default coefficients,
	// plus small helpers shared with the grid/inspect code for role classification.
	// [KR] 명시적인 ThermalBuildingExtension(XML에 정의된 역할/계수)을 가진 건물의 열 프로필을
	// 해석하거나, 역할 기반 기본 계수를 계산합니다. 또한 그리드/검사 코드와 공유되는
	// 역할 분류용 소규모 헬퍼들을 포함합니다.
	public static partial class ThermalBuildingResolver
	{
		/// <summary>Base exchange when a vent-like def has no XML thermalExchangeCoeff.</summary>
		private const float DefaultVentExchangeBase = 1f;

		/// <summary>
		/// [EN] Resolves a building's thermal role and exchange coefficient. Buildings with an
		/// explicit ThermalBuildingExtension use its XML-defined role/coeff; everything else falls
		/// through to automatic classification based on vanilla building properties.
		/// [KR] 건물의 열 역할과 교환 계수를 해석합니다. 명시적인 ThermalBuildingExtension이 있는
		/// 건물은 XML에 정의된 역할/계수를 사용하고, 그 외에는 바닐라 건물 속성을 기반으로 한
		/// 자동 분류로 넘어갑니다.
		/// </summary>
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
				ApplyVentilatingDoorProfile(building, ext, ref profile);
				return true;
			}

			if (!TryResolveAutoProfile(building, out profile))
			{
				return false;
			}

			ApplyVentilatingDoorProfile(building, null, ref profile);
			return true;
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

		/// <summary>
		/// Wall-mounted decorations and side-only attachments must not override wall cells.
		/// Through-wall vents/coolers (vanilla or Replace Stuff) still participate.
		/// </summary>
		private static bool ShouldSkipThermalExchange(Building building) =>
			IsWallMountedAttachment(building) && !IsThroughWallThermalBuilding(building);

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
