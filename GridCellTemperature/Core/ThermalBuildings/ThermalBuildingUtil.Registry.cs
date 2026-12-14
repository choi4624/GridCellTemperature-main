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

				TemperatureGrid.GridForThing(building)?.RegisterThermalSource(building);
			}
		}

		public static void UnregisterThermalSource(Building building, Map map = null)
		{
			map ??= building?.Map;
			TemperatureGrid.GridForThing(building, map)?.UnregisterThermalSource(building);
		}

		public static void UnregisterVent(Building building, Map map = null)
		{
			map ??= building?.Map;
			TemperatureGrid.GridForThing(building, map)?.UnregisterVent(building);
		}

		public static void ForgetAppliedThermalState(Building building, Map map = null)
		{
			map ??= building?.Map;
			TemperatureGrid.GridForThing(building, map)?.ForgetAppliedThermalState(building);
		}

		/// <summary>
		/// [EN] Re-applies thermal state for every artificial building on the map. Used after map
		/// load, when mod settings change, and every 600 ticks. Buildings whose resolved state
		/// has not changed do not rewrite cell coefficients.
		/// [KR] 맵의 모든 인공 건물에 대해 열 상태를 다시 적용합니다. 맵 로드 후, 모드 설정 변경 시,
		/// 그리고 600틱마다 사용됩니다. 해석 결과가 그대로인 건물은 셀 계수를 다시 쓰지 않습니다.
		/// </summary>
		public static void RefreshAllBuildings(Map map)
		{
			if (map == null)
			{
				return;
			}

			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				RefreshListedBuildings(map);
				return;
			}

			var floors = LogicalFloorsBridge.FloorsOf(map);
			for (var i = 0; i < floors.Length; i++)
			{
				using (LogicalFloorsBridge.Enter(map, floors[i]))
				using (LogicalFloorsBridge.UseFloorFields(map, floors[i]))
				{
					// ListerThings is shared. Swapped thing grid holds this floor's buildings;
					// RecomputeCell also reads map.thingGrid / edifice through those fields.
					// ListerThings는 공용입니다. 갈아 끼운 물건 격자에 이 층 건물이 있고,
					// RecomputeCell도 map.thingGrid / edifice를 그 필드로 읽습니다.
					RefreshThingGrid(map);
				}
			}
		}

		private static void RefreshThingGrid(Map map)
		{
			var size = map.Size;
			var grid = map.thingGrid;
			for (var z = 0; z < size.z; z++)
			{
				for (var x = 0; x < size.x; x++)
				{
					var things = grid.ThingsListAtFast(new IntVec3(x, 0, z));
					for (var i = 0; i < things.Count; i++)
					{
						if (things[i] is not Building building || building.def.building == null || building.def.building.isNaturalRock)
						{
							continue;
						}

						UpdateBuilding(building);
						RegisterThermalSource(building);
					}
				}
			}
		}

		private static void RefreshListedBuildings(Map map)
		{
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
