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
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return;
			}

			grid.PushHeat(cell, energy);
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

			var baseHeatTransferCoefficient = Settings.baseHeatTransferCoefficient.Value;
			_pushHeatGrid[index.Value] += energy / baseHeatTransferCoefficient * baseHeatTransferCoefficient;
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
			_ventilationGrids[index] = value;
		}

		public void SetWallThermalCoeff(IntVec3 c, float? value)
		{
			var index = CellIndicesUtility.CellToIndex(c, _map.Size.x);
			_wallThermalCoeffs[index] = value;
		}
	}
}
