using System.Collections.Generic;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Public API for building integrations: pushing heat, registering/unregistering thermal
	// sources and vents, and per-cell ventilation/wall-coefficient overrides. PushHeat queues its
	// write if the async tick is in flight (_dataLock) so worker threads never race with it.
	// [KR] 건물 연동을 위한 공개 API입니다: 열 추가, 열원/환풍구 등록·해제, 셀 단위 환기/벽
	// 계수 오버라이드를 담당합니다. 비동기 틱이 진행 중이면(_dataLock) PushHeat은 쓰기를 큐에
	// 넣어 워커 스레드와 경쟁하지 않도록 합니다.
	public partial class TemperatureGrid
	{
		public static void PushHeat(Map map, IntVec3 cell, float energy)
		{
			var grid = GridForHeat(map, null, cell);
			if (grid == null)
			{
				return;
			}

			grid.PushHeat(cell, energy);
		}

		/// <summary>
		/// Push heat onto an explicit Logical Floors floor (stair exchanger, etc.).
		/// 지정한 Logical Floors 층에 열을 넣습니다 (계단 열교환기 등).
		/// </summary>
		public static void PushHeatOnFloor(Map map, int floor, IntVec3 cell, float energy)
		{
			if (map == null || energy == 0f)
			{
				return;
			}

			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				PushHeat(map, cell, energy);
				return;
			}

			GetOrCreateFloor(map, floor)?.PushHeat(cell, energy);
		}

		public static float GetTemperatureOnFloor(Map map, int floor, IntVec3 cell)
		{
			if (map == null)
			{
				return 21f;
			}

			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return GetTemperature(map, cell);
			}

			var grid = GetOrCreateFloor(map, floor);
			return grid != null ? grid.GetTemperature(cell) : map.mapTemperature.OutdoorTemp;
		}

		/// <summary>
		/// Heat from a building. Without Logical Floors this is the same as <see cref="PushHeat(Map, IntVec3, float)"/>.
		/// With floors, the heat lands on the floor tile under the cell, starting from the building's own floor.
		/// 건물이 내는 열입니다. Logical Floors가 없으면 <see cref="PushHeat(Map, IntVec3, float)"/>와 같습니다.
		/// 층이 있으면 건물이 선 층에서 시작해, 그 칸에 바닥 타일이 있는 층에만 열을 넣습니다.
		/// </summary>
		public static void PushHeatFrom(Thing source, IntVec3 cell, float energy)
		{
			var map = source?.Map;
			if (map == null)
			{
				return;
			}

			var grid = GridForHeat(map, source, cell);
			grid?.PushHeat(cell, energy);
		}

		/// <summary>
		/// [EN] Sends heat straight into the shared outdoor reservoir instead of a single cell, so it
		/// does not pile up on one tile. Used for vented (roofed) cooler exhaust.
		/// [KR] 한 칸에 쌓이지 않고 공유 실외 저장소로 바로 들어가는 열입니다. 지붕이 있는 냉방기의
		/// 배기 열에 사용합니다.
		/// </summary>
		public static void PushOutdoorHeatFrom(Thing source, IntVec3 cell, float energy)
		{
			var map = source?.Map;
			if (map == null || energy == 0f)
			{
				return;
			}

			var grid = GridForHeat(map, source, cell);
			grid?.PushOutdoorHeat(energy);
		}

		public void PushOutdoorHeat(float energy)
		{
			lock (_outdoorHeatLock)
			{
				_pendingOutdoorHeat += energy;
			}
		}

		private static TemperatureGrid GridForHeat(Map map, Thing source, IntVec3 cell)
		{
			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return GetTemperatureGrid(map);
			}

			var preferred = source != null
				? LogicalFloorsBridge.FloorOf(source)
				: LogicalFloorsBridge.ResolveFloor(map);
			var floor = LogicalFloorsBridge.CellFloor(map, preferred, cell);
			return GetOrCreateFloor(map, floor);
		}

		/// <summary>
		/// [EN] Adds heat energy to a cell's pending buffer. If the async simulation tick is
		/// currently running, the write is queued and applied at the start of the next tick.
		/// [KR] 셀의 대기 버퍼에 열 에너지를 추가합니다. 비동기 시뮬레이션 틱이 진행 중이면
		/// 쓰기를 큐에 넣어 다음 틱 시작 시 적용합니다.
		/// </summary>
		public void PushHeat(IntVec3 cell, float energy)
		{
			// nexttick이 비동기로 처리되어서 처리중이면 끝날때 까지 기다렸다가 반영함
			if (_dataLock)
			{
				_pushHeatWaitQueue.Enqueue((cell, energy));
				return;
			}

			var index = CellToIndex(cell.x, cell.z, _map.Size);
			if (index == null)
			{
				return;
			}

			// Logical Floors: a heat source sits on a building cell (not air). That cell keeps only
			// wallDiffusivity of the heat and then barely exchanges with the room. Spread the heat
			// into the open air next to it instead, on this floor only.
			// Logical Floors: 열원은 건물 칸(비공기)에 있어서 열의 wallDiffusivity만 남고 방과 거의
			// 섞이지 않습니다. 이 층에서만, 옆의 공기 칸으로 나눠 넣습니다.
			if (!_airCellGrid[index.Value] && LogicalFloorsBridge.UsePerFloorTemperature(_map)
				&& TrySpreadToAir(cell, energy))
			{
				return;
			}

			var baseHeatTransferCoefficient = Settings.baseHeatTransferCoefficient.Value;
			_pushHeatGrid[index.Value] += energy / baseHeatTransferCoefficient * baseHeatTransferCoefficient;
		}

		private bool TrySpreadToAir(IntVec3 cell, float energy)
		{
			var size = _map.Size;
			var count = 0;
			foreach (var dir in GenAdj.CardinalDirections)
			{
				var n = CellToIndex(cell.x + dir.x, cell.z + dir.z, size);
				if (n.HasValue && _airCellGrid[n.Value])
				{
					count++;
				}
			}

			if (count == 0)
			{
				return false;
			}

			var share = energy / count;
			foreach (var dir in GenAdj.CardinalDirections)
			{
				var n = CellToIndex(cell.x + dir.x, cell.z + dir.z, size);
				if (n.HasValue && _airCellGrid[n.Value])
				{
					_pushHeatGrid[n.Value] += share;
				}
			}

			return true;
		}

		public void PruneThermalSources()
		{
			_thermalSourceBuildings.RemoveWhere(b => b == null || !b.Spawned);
		}

		public IEnumerable<Building> ThermalSources => _thermalSourceBuildings;

		public void RegisterThermalSource(Building building)
		{
			if (building != null)
			{
				_thermalSourceBuildings.Add(building);
			}
		}

		public void UnregisterThermalSource(Building building)
		{
			if (building != null)
			{
				_thermalSourceBuildings.Remove(building);
			}
		}

		public void RegisterVent(Building building)
		{
			if (building != null)
			{
				_ventBuildings.Add(building);
			}
		}

		public void UnregisterVent(Building building)
		{
			if (building != null)
			{
				_ventBuildings.Remove(building);
			}
		}

		public string GetVentLinkInspectInfo(Building building)
		{
			if (building == null)
			{
				return null;
			}

			for (var i = 0; i < _ventLinks.Count; i++)
			{
				var link = _ventLinks[i];
				if (link.Building != building)
				{
					continue;
				}

				if (link.A.IsOutdoor && link.B.IsOutdoor)
				{
					return "GridCellTemperature.ThermalVentOutdoorOutdoor".Translate();
				}

				if (link.A.IsOutdoor || link.B.IsOutdoor)
				{
					return "GridCellTemperature.ThermalVentIndoorOutdoor".Translate();
				}

				return "GridCellTemperature.ThermalVentIndoorMerge".Translate();
			}

			return null;
		}

		public static void SetVentilationCell(Map map, IntVec3 c, float? value)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return;
			}

			grid.SetVentilationCell(c, value);
		}

		public void SetVentilationCell(IntVec3 c, float? value)
		{
			SetThermalExchange(c, value);
		}

		public void SetThermalExchange(IntVec3 c, float? value)
		{
			var index = CellIndicesUtility.CellToIndex(c, _map.Size.x);
			if (_ventilationGrids[index] != value)
			{
				_ventilationGrids[index] = value;
				MarkDiffusionDirty();
			}
		}

		public void SetWallThermalCoeff(IntVec3 c, float? value)
		{
			var index = CellIndicesUtility.CellToIndex(c, _map.Size.x);
			if (_wallThermalCoeffs[index] != value)
			{
				_wallThermalCoeffs[index] = value;
				MarkDiffusionDirty();
			}
		}
	}
}
