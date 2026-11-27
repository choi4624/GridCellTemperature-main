// Index for the ThermalBuildings/ helpers. Sits beside the folder (same pattern as
// Access/HarmonyPatches.cs next to Access/Patches/) so it is visible as a peer entry point
// instead of sorting mid-list among ThermalBuilding*.cs.
//
// ThermalBuildings/ 헬퍼 인덱스입니다. Access/HarmonyPatches.cs가 Patches/ 옆에 있는 것과 같이
// 폴더 옆에 두어, ThermalBuilding*.cs 알파벳 정렬 중간에 묻히지 않고 동등한 진입점으로 보이게 합니다.

using System;
using GridCellTemperature.Defs;

namespace GridCellTemperature.Core
{
	/// <summary>
	/// EN: Area map for thermal building resolve/apply/registry. Patches under
	/// <c>ThermalBuildingLifecyclePatches</c> call into these APIs; tests should call the same
	/// methods directly (e.g. <see cref="ThermalBuildingUtil.UpdateBuilding"/>) after constructing
	/// a <see cref="TemperatureGrid"/>.
	/// KR: 열 건물 해석/적용/레지스트리 영역 지도입니다.
	/// <c>ThermalBuildingLifecyclePatches</c>가 이 API를 호출하며, 테스트도
	/// <see cref="TemperatureGrid"/> 생성 후 같은 메서드(예: <see cref="ThermalBuildingUtil.UpdateBuilding"/>)를
	/// 직접 호출하면 됩니다.
	/// </summary>
	public static class ThermalBuildingAreas
	{
		public static readonly Type Util = typeof(ThermalBuildingUtil);
		public static readonly Type Resolver = typeof(ThermalBuildingResolver);
		public static readonly Type Profile = typeof(ResolvedThermalProfile);
		public static readonly Type Role = typeof(ThermalBuildingRole);

		/// <summary>ThermalBuildings/ThermalBuildingUtil.Apply.cs</summary>
		public static class Apply
		{
			public static readonly string UpdateBuilding = nameof(ThermalBuildingUtil.UpdateBuilding);
		}

		/// <summary>ThermalBuildings/ThermalBuildingUtil.State.cs</summary>
		public static class State
		{
			public static readonly string IsRegulatedThermalState = nameof(ThermalBuildingUtil.IsRegulatedThermalState);
			public static readonly string IsVacuumPassableActive = nameof(ThermalBuildingUtil.IsVacuumPassableActive);
			public static readonly string IsVentilationActive = nameof(ThermalBuildingUtil.IsVentilationActive);
			public static readonly string IsThermalSourceActive = nameof(ThermalBuildingUtil.IsThermalSourceActive);
		}

		/// <summary>ThermalBuildings/ThermalBuildingUtil.Registry.cs</summary>
		public static class Registry
		{
			public static readonly string RegisterThermalSource = nameof(ThermalBuildingUtil.RegisterThermalSource);
			public static readonly string UnregisterThermalSource = nameof(ThermalBuildingUtil.UnregisterThermalSource);
			public static readonly string UnregisterVent = nameof(ThermalBuildingUtil.UnregisterVent);
			public static readonly string ForgetAppliedThermalState = nameof(ThermalBuildingUtil.ForgetAppliedThermalState);
			public static readonly string RefreshAllBuildings = nameof(ThermalBuildingUtil.RefreshAllBuildings);
		}

		/// <summary>ThermalBuildings/ThermalBuildingUtil.Sources.cs</summary>
		public static class Sources
		{
			public static readonly string ApplyThermalSources = nameof(ThermalBuildingUtil.ApplyThermalSources);
		}

		/// <summary>ThermalBuildings/ThermalBuildingUtil.Inspect.cs</summary>
		public static class Inspect
		{
			public static readonly string GetInspectThermalInfo = nameof(ThermalBuildingUtil.GetInspectThermalInfo);
		}

		/// <summary>ThermalBuildings/ThermalBuildingResolver.Explicit.cs</summary>
		public static class ResolverExplicit
		{
			public static readonly string TryResolveProfile = nameof(ThermalBuildingResolver.TryResolveProfile);
			public static readonly string GetDefaultCoeffForRole = nameof(ThermalBuildingResolver.GetDefaultCoeffForRole);
			public static readonly string NeedsPeriodicUpdate = nameof(ThermalBuildingResolver.NeedsPeriodicUpdate);
		}

		/// <summary>ThermalBuildings/ThermalBuildingResolver.Auto.cs</summary>
		public static class ResolverAuto
		{
			public static readonly string IsBuildingOnTop = nameof(ThermalBuildingResolver.IsBuildingOnTop);
			public static readonly string IsWallLike = nameof(ThermalBuildingResolver.IsWallLike);
		}
	}
}
