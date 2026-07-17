using GridCellTemperature.Defs;

namespace GridCellTemperature.Core
{
	// [EN] Per-tick heat/cold injection for registered thermal source buildings (heaters, coolers,
	// and modded equivalents defined via ThermalBuildingExtension).
	// [KR] 등록된 열원 건물(난방기, 냉방기, 그리고 ThermalBuildingExtension으로 정의된 모드 건물)에
	// 대한 매 틱 냉난방 주입을 처리합니다.
	public static partial class ThermalBuildingUtil
	{
		/// <summary>
		/// [EN] Pushes heat or cold for every active registered thermal source into the grid at its
		/// position, scaled from per-second rates to the current tick interval.
		/// [KR] 활성 상태인 등록된 모든 열원에 대해, 초당 비율을 현재 틱 간격에 맞춰 환산한 뒤
		/// 그 위치의 그리드에 열 또는 냉기를 주입합니다.
		/// </summary>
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
	}
}
