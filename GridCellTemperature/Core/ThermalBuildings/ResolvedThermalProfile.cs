using GridCellTemperature.Defs;

namespace GridCellTemperature.Core
{
	// [EN] Immutable result of resolving a building's thermal role and exchange coefficient,
	// returned by ThermalBuildingResolver and consumed by ThermalBuildingUtil when applying
	// thermal state to the grid.
	// [KR] 건물의 열 역할과 교환 계수를 해석한 결과를 담는 불변 구조체입니다.
	// ThermalBuildingResolver가 반환하며, ThermalBuildingUtil이 그리드에 열 상태를
	// 적용할 때 사용됩니다.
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
}
