using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Registration bookkeeping for the temperature grid's thermal source and vent sets, plus
	// the full-map refresh entry point used on spawn/load and when settings change.
	// [KR] 온도 그리드의 열원 및 환풍구 목록에 대한 등록/해제 처리와, 스폰/로드 시 또는
	// 설정 변경 시 사용되는 맵 전체 새로고침 진입점을 담당합니다.
	public static partial class ThermalBuildingUtil
	{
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

		/// <summary>
		/// [EN] Re-applies thermal state for every artificial building on the map. Used after map
		/// load and whenever mod settings change, since cached per-cell coefficients may be stale.
		/// [KR] 맵의 모든 인공 건물에 대해 열 상태를 다시 적용합니다. 캐시된 셀별 계수가
		/// 오래되었을 수 있으므로 맵 로드 후와 모드 설정 변경 시에 사용됩니다.
		/// </summary>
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
	}
}
