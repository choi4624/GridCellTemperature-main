using System;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] The two-phase per-tick simulation driver. PreSimulationTick runs synchronously on the
	// main thread to snapshot rooms/vents and drain queued writes; AsyncSimulationTick runs the
	// actual diffusion and room-average update, parallelized across cells/groups, and is invoked
	// from a background Task (see TemperatureGrid.Lifecycle.cs).
	// [KR] 두 단계로 이루어진 틱 시뮬레이션 드라이버입니다. PreSimulationTick은 메인 스레드에서
	// 동기적으로 실행되어 방/환풍구 상태를 스냅샷하고 대기 중인 쓰기를 반영합니다.
	// AsyncSimulationTick은 실제 확산 및 방 평균 갱신을 셀/그룹 단위로 병렬화하여 수행하며,
	// 백그라운드 Task에서 호출됩니다 (TemperatureGrid.Lifecycle.cs 참고).
	public partial class TemperatureGrid
	{
		/// <summary>
		/// [EN] Main-thread preparation for a simulation tick: refreshes room/outdoor cell
		/// membership, rebuilds vent links, applies outdoor-outdoor vent transfers, and drains
		/// any heat/room-temperature writes that were queued while the previous tick was running.
		/// [KR] 시뮬레이션 틱을 위한 메인 스레드 준비 작업입니다: 방/실외 셀 소속을 갱신하고,
		/// 환풍구 링크를 재구성하고, 실외-실외 환풍구 전달을 적용하며, 이전 틱이 실행 중일 때
		/// 큐에 쌓인 열/방 온도 쓰기를 모두 반영합니다.
		/// </summary>
		protected void PreSimulationTick()
		{
			CaptureVacuumBiome();

			if (!_holdFloorSnapshot)
			{
				ClearFloorSnapshot();
			}

			var mapSizeX = _map.Size.x;

			foreach (var (roomId, roomTemperature) in _roomTemperatures)
			{
				roomTemperature.IsValid = false;
			}

			Array.Clear(_airCellGrid, 0, _airCellGrid.Length);
			Array.Clear(_outdoorCellGrid, 0, _outdoorCellGrid.Length);
			_indoorCellCount = 0;
			_outdoorCellCount = 0;

			foreach (var room in SimulationRooms())
			{
				var cells = room.Cells;
				var isOutdoorRoom = room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;

				if (!isOutdoorRoom)
				{
					if (!_roomTemperatures.TryGetValue(room.ID, out RoomTemperature roomTemperature))
					{
						roomTemperature = new RoomTemperature();
						_roomTemperatures.Add(room.ID, roomTemperature);
					}

					roomTemperature.IsValid = true;
					roomTemperature.Cells.Clear();
					roomTemperature.Cells.AddRange(cells);
				}

				foreach (var cell in cells)
				{
					var index = CellIndicesUtility.CellToIndex(cell, mapSizeX);
					_airCellGrid[index] = true;
					if (isOutdoorRoom)
					{
						_outdoorCellGrid[index] = true;
						_outdoorCellCount++;
					}
					else
					{
						_indoorCellCount++;
					}
				}
			}

			foreach (var key in _roomTemperatures.Where(kv => !kv.Value.IsValid).Select(kv => kv.Key).ToList())
			{
				_roomTemperatures.Remove(key);
			}

			RebuildVentLinks();
			ApplyOutdoorOutdoorVentTransfers();

			foreach (var (cell, energy) in _pushHeatWaitQueue)
			{
				PushHeat(cell, energy);
			}
			_pushHeatWaitQueue.Clear();

			ThermalBuildingUtil.ApplyThermalSources(this);

			foreach (var (roomId, temperature) in _roomTemperaturesWaitQueue)
			{
				SetRoomAverageTemperature(roomId, temperature);
			}
			_roomTemperaturesWaitQueue.Clear();

			RebuildActiveCells();
		}

		/// <summary>
		/// [EN] Runs the parallel diffusion pass (per cell) followed by the parallel room-group
		/// pass (outdoor leak + room averaging), then absorbs any outdoor-leaked heat and flips
		/// the double-buffered temperature index. Runs off the main thread; sets _dataLock while
		/// active so main-thread writers queue their changes instead of racing the arrays.
		/// [KR] 셀 단위 병렬 확산 패스를 실행한 뒤, 방 그룹 단위 병렬 패스(실외 누출 + 방 평균화)를
		/// 실행하고, 실외로 누출된 열을 흡수한 뒤 더블 버퍼 온도 인덱스를 전환합니다. 메인 스레드가
		/// 아닌 곳에서 실행되며, 실행 중에는 _dataLock을 설정해 메인 스레드 쓰기가 배열과 경쟁하지
		/// 않고 큐에 쌓이도록 합니다.
		/// </summary>
		protected Task AsyncSimulationTick()
		{
			var size = _map.Size;

			var prev = CurrentTemperatures;
			var next = NextTemperatures;
			var outdoorTemperature = _hasFloorSnapshot ? _capturedOutdoorTemp : EffectiveOutdoorTemperature;
			var baseOutdoorTemperature = _map.mapTemperature.OutdoorTemp;
			var roofGrid = _map.roofGrid;

			_dataLock = true;
			float ventLeakedHeat = 0f;
			{
				Parallel.For(0, _pushHeatGrid.Length,
					i =>
					{
						var heat = _pushHeatGrid[i];
						if (heat == 0f)
						{
							return;
						}

						_pushHeatGrid[i] = 0f;

						if (!_airCellGrid[i])
						{
							heat *= Settings.wallDiffusivity.Value;
						}
						prev[i] += heat;
					});

				// Preserve temps outside the active set (void on sparse upper floors), then
				// diffuse only air + wall-shell cells.
				// 활성 집합 밖(성긴 위층 보이드) 온도는 유지하고, 공기·벽 껍질만 확산합니다.
				System.Array.Copy(prev, next, prev.Length);
				var activeCount = _activeCellCount;
				var active = _activeCellIndices;
				var fullMap = activeCount <= 0 || activeCount >= prev.Length;
				PrepareDiffusion(size, roofGrid, fullMap);
				if (fullMap)
				{
					Parallel.For(0, prev.Length,
						i =>
						{
							next[i] = NextCellTemperature(i, prev, size, outdoorTemperature);
						});
				}
				else
				{
					Parallel.For(0, activeCount,
						a =>
						{
							var i = active[a];
							next[i] = NextCellTemperature(i, prev, size, outdoorTemperature);
						});
				}

				var roomGroups = BuildVentMergedRoomGroups();
				var ventLeakLock = new object();
				Parallel.ForEach(roomGroups,
					(group) =>
					{
						float sum = 0f;
						var rt = group.Temperature;
						var offset = group.TemperatureOffset;
						var coefficient = Settings.roomDiffusivity.Value;

						if (group.LeakToOutdoor)
						{
							var roomCells = Mathf.Max(1, group.Cells.Count);
							var ventCountFactor = Mathf.Max(1, group.OutdoorVentCount);
							var roomSizeFactor = Mathf.Clamp(ventCountFactor / Mathf.Sqrt(roomCells), 0.05f, 1f);
							var leakRate = Mathf.Clamp01(
								coefficient
								* group.OutdoorLeakMultiplier
								* roomSizeFactor);
							var dT = outdoorTemperature - rt;
							var outdoorStep = dT * leakRate;
							var baseMaxDelta = Mathf.Max(0f, Settings.ventOutdoorMaxDeltaPerTick.Value);
							if (baseMaxDelta > 0f)
							{
								// Heat flow is already proportional to dT. Scale the clamp as well so
								// larger temperature gaps converge faster, using the full sim range.
								var normalizedDiff = Mathf.Clamp01(Mathf.Abs(dT) / (MaxTemperature - MinTemperature));
								var diffFactor = 0.5f + normalizedDiff * 2.5f;
								var maxDelta = baseMaxDelta * diffFactor;
								outdoorStep = Mathf.Clamp(outdoorStep, -maxDelta, maxDelta);
							}

							rt += outdoorStep;
							// Room cooling (outdoorStep < 0) dumps heat outdoors; warming draws from outdoors.
							var transferredHeat = -outdoorStep * group.Cells.Count;
							if (transferredHeat != 0f)
							{
								lock (ventLeakLock)
								{
									ventLeakedHeat += transferredHeat;
								}
							}
						}

						foreach (var cell in group.Cells)
						{
							var cellIndex = CellIndicesUtility.CellToIndex(cell, size.x);
							var temperature = next[cellIndex] + offset;
							if (coefficient > 0f)
							{
								var d = rt - temperature;
								temperature += d * coefficient;
							}

							next[cellIndex] = temperature;
							sum += temperature;
						}

						var cellCount = group.Cells.Count;
						var newRoomAvgTemperature = cellCount > 0 ? sum / cellCount : rt;
						foreach (var roomId in group.MemberRoomIds)
						{
							if (_roomTemperatures.TryGetValue(roomId, out var roomTemperature))
							{
								roomTemperature.Temperature = newRoomAvgTemperature;
								roomTemperature.TemperatureOffset = 0f;
							}
						}
					});

				_currentIndex = (_currentIndex + 1) % 2;
				System.Threading.Volatile.Write(ref _publishedTemperatures, next);
			}

			float directOutdoorHeat;
			lock (_outdoorHeatLock)
			{
				directOutdoorHeat = _pendingOutdoorHeat;
				_pendingOutdoorHeat = 0f;
			}

			AbsorbOutdoorCellHeat(ventLeakedHeat + directOutdoorHeat);
			_dataLock = false;

			InvalidateRoomTemperatureReadCache();

			_simTicks++;
			System.Threading.Interlocked.Increment(ref TemperatureCellBoolDrawer.SimulationStamp);
			var temperatureDrawer = _map.mapTemperature.Drawer as TemperatureCellBoolDrawer;
			if (temperatureDrawer != null)
			{
				temperatureDrawer.MarkTemperatureAsDirty();
			}

			return Task.CompletedTask;
		}
	}
}
