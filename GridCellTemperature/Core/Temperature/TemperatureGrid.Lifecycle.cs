using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Map/game lifecycle hooks: initial temperature seeding, save/load, and the static
	// entry points that kick off the per-tick simulation across all maps. RunTemperatureSimulation
	// runs on the main thread; AsyncTemperatureSimulation fans out grid ticks to worker threads
	// via Task.Run and waits for them all before returning.
	// [KR] 맵/게임 생명주기 훅입니다: 초기 온도 시딩, 세이브/로드, 그리고 모든 맵의 틱 시뮬레이션을
	// 시작하는 static 진입점을 포함합니다. RunTemperatureSimulation은 메인 스레드에서 실행되고,
	// AsyncTemperatureSimulation은 Task.Run으로 워커 스레드에 각 맵의 틱을 분산시킨 뒤 모두 끝날
	// 때까지 대기합니다.
	public partial class TemperatureGrid
	{
		public void OnFinalizeInit()
		{
			if (!_resetTemperatureFlag)
			{
				return;
			}
			_resetTemperatureFlag = false;

			var cellIndices = _map.cellIndices;
			// 모드가 중간에 추가되었으면 기존 온도로 초기화 시켜준다
			var outdoorTemperature = EffectiveOutdoorTemperature;
			var temperatures = CurrentTemperatures;
			for (var i = 0; i < temperatures.Length; i++)
			{
				temperatures[i] = outdoorTemperature;
			}
			foreach (var room in _map.regionGrid.AllRooms)
			{
				if (room.UsesOutdoorTemperature)
				{
					continue;
				}

				var roomTemperature = room.Temperature;
				foreach (var cell in room.Cells)
				{
					var index = cellIndices.CellToIndex(cell);
					temperatures[index] = roomTemperature;
				}
			}
		}

		public void ExposeData()
		{
			if (Scribe.mode == LoadSaveMode.LoadingVars)
			{
				_resetTemperatureFlag = false;
			}

			var curTemperatures = CurrentTemperatures;
			var temperatures = new float[curTemperatures.Length];

			Array.Copy(curTemperatures, temperatures, curTemperatures.Length);

			const float ExposeConstant = 100f;
			MapExposeUtility.ExposeInt(_map, (IntVec3 c) => (int)(temperatures[_map.cellIndices.CellToIndex(c)] * ExposeConstant), delegate (IntVec3 c, int val)
			{
				temperatures[_map.cellIndices.CellToIndex(c)] = val / ExposeConstant;
			}, "gridTemperatures");

			Scribe_Values.Look(ref _outdoorTemperatureOffset, "outdoorTemperatureOffset", 0f);

			Array.Copy(temperatures, curTemperatures, temperatures.Length);
		}

		/// <summary>
		/// [EN] Kicks off one simulation tick for every registered map's grid on the main thread,
		/// then launches the async worker phase. No-ops if a previous tick is still running.
		/// [KR] 등록된 모든 맵 그리드의 시뮬레이션 틱을 메인 스레드에서 시작하고, 비동기 워커 단계를
		/// 실행합니다. 이전 틱이 아직 실행 중이면 아무 것도 하지 않습니다.
		/// </summary>
		public static void RunTemperatureSimulation()
		{
			if (_isRunningSimulation)
			{
				return;
			}
			_isRunningSimulation = true;

			if (Settings.viewSimTickTime.Value)
			{
				_tickStart = Time.realtimeSinceStartup;
			}

			foreach (var (map, grid) in temperatureGrids)
			{
				if (LogicalFloorsBridge.UsePerFloorTemperature(grid.Map))
				{
					PrepareLogicalFloorGrids(grid);
				}
				else
				{
					grid.PreSimulationTick();
				}
			}

			Task.Run(AsyncTemperatureSimulation);
		}

		private static Task AsyncTemperatureSimulation()
		{
			try
			{
				List<Task> tasks = [];
				foreach (var (map, grid) in temperatureGrids)
				{
					if (LogicalFloorsBridge.UsePerFloorTemperature(grid.Map))
					{
						RunLogicalFloorAsync(grid, tasks);
					}
					else
					{
						tasks.Add(grid.AsyncSimulationTick());
					}
				}

				Task.WaitAll([.. tasks]);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
			}
			finally
			{
				_isRunningSimulation = false;
			}

			if (Settings.viewSimTickTime.Value)
			{
				_tickTime = Time.realtimeSinceStartup - _tickStart;
			}

			return Task.CompletedTask;
		}
	}
}
