using System.Threading;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Read/write accessors for cell and room-average temperature, plus the main-thread-only
	// per-tick read cache for room averages. GetRoomAverageTemperature is safe to call from any
	// thread; the cache is only populated/consulted when called from the main thread (MainThreadId).
	// [KR] 셀/방 평균 온도의 읽기·쓰기 접근자와, 메인 스레드 전용 틱 단위 방 평균 읽기 캐시를
	// 담당합니다. GetRoomAverageTemperature는 어느 스레드에서든 호출해도 안전하며, 캐시는
	// 메인 스레드(MainThreadId)에서 호출될 때만 채워지고 조회됩니다.
	public partial class TemperatureGrid
	{
		public static float GetTemperature(Map map, IntVec3 cell)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return map.mapTemperature.OutdoorTemp;
			}

			return grid.GetTemperature(cell);
		}
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		public float GetTemperature(IntVec3 cell)
		{
			return _publishedTemperatures[cell.z * _mapSizeX + cell.x];
		}

		public static float GetRoomAverageTemperature(Map map, int roomId)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return map.mapTemperature.OutdoorTemp;
			}

			return grid.GetRoomAverageTemperature(roomId);
		}

		/// <summary>
		/// [EN] Returns the cached (main thread) or freshly computed (any other thread) average
		/// temperature for a room. The per-tick cache is only used/updated on the main thread.
		/// [KR] 메인 스레드에서는 캐시된 값을, 그 외 스레드에서는 즉시 계산한 방 평균 온도를
		/// 반환합니다. 틱 단위 캐시는 메인 스레드에서만 사용/갱신됩니다.
		/// </summary>
		public float GetRoomAverageTemperature(int roomId)
		{
			var onMainThread = Thread.CurrentThread.ManagedThreadId == MainThreadId;

			lock (_roomTempLock)
			{
				if (onMainThread)
				{
					EnsureRoomTempReadCacheTickUnsafe();

					if (_roomTempReadCache.TryGetValue(roomId, out var cached))
					{
						return cached;
					}
				}

				var temperature = ReadRoomAverageTemperatureUncached(roomId);

				if (onMainThread)
				{
					_roomTempReadCache[roomId] = temperature;
				}

				return temperature;
			}
		}

		private float ReadRoomAverageTemperatureUncached(int roomId)
		{
			if (_roomTemperatures.TryGetValue(roomId, out var item))
			{
				return item.Temperature;
			}

			return EffectiveOutdoorTemperature;
		}

		public void InvalidateRoomTemperatureReadCache()
		{
			lock (_roomTempLock)
			{
				_roomTempReadCache.Clear();
				_roomTempReadCacheTick = -1;
			}
		}

		private void EnsureRoomTempReadCacheTickUnsafe()
		{
			var tick = Find.TickManager.TicksGame;
			if (tick == _roomTempReadCacheTick)
			{
				return;
			}

			_roomTempReadCache.Clear();
			_roomTempReadCacheTick = tick;
		}

		public void SetRoomAverageTemperature(int roomId, float temperature)
		{
			if (_dataLock)
			{
				_roomTemperaturesWaitQueue.Enqueue((roomId, temperature));
				return;
			}

			lock (_roomTempLock)
			{
				_roomTempReadCache.Remove(roomId);

				if (_roomTemperatures.TryGetValue(roomId, out var item))
				{
					// 초기화 상황이 아니면 세팅된 온도의 차이만큼 방 전체온도를 낮춘다
					var d = temperature - item.Temperature;
					item.TemperatureOffset += d;
					return;
				}

				item = new RoomTemperature();
				_roomTemperatures.Add(roomId, item);
				item.Temperature = temperature;
			}
		}
	}
}
