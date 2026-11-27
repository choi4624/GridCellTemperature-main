using System.Collections.Concurrent;
using System.Collections.Generic;
using Verse;

namespace GridCellTemperature.Core
{
	// Per-floor temperature grids. Used only while LogicalFloorsBridge.UsePerFloorTemperature
	// is true. Ground-only maps and games without dd.Logical Floors never enter this path.
	// 층별 온도 그리드입니다. LogicalFloorsBridge.UsePerFloorTemperature가 true일 때만 탑니다.
	// dd.Logical Floors가 없거나 지상만 있는 맵은 이 경로로 들어오지 않습니다.
	public partial class TemperatureGrid
	{
		private static readonly ConcurrentDictionary<long, TemperatureGrid> floorTemperatureGrids = new();

		private bool _holdFloorSnapshot;
		private bool _hasFloorSnapshot;
		private byte[] _roofKinds;
		private float _capturedOutdoorTemp;

		internal static long FloorKey(int mapId, int floor) => ((long)mapId << 32) | (uint)floor;

		internal static TemperatureGrid GetOrCreateFloor(Map map, int floor)
		{
			if (map == null)
			{
				return null;
			}

			if (floor == 0)
			{
				temperatureGrids.TryGetValue(map.uniqueID, out var primary);
				return primary;
			}

			var key = FloorKey(map.uniqueID, floor);
			if (floorTemperatureGrids.TryGetValue(key, out var existing))
			{
				return existing;
			}

			var created = new TemperatureGrid(map, floor, false);
			var outdoor = map.mapTemperature.OutdoorTemp;
			for (var i = 0; i < created._temperatures1.Length; i++)
			{
				created._temperatures1[i] = outdoor;
				created._temperatures2[i] = outdoor;
			}

			created._resetTemperatureFlag = false;
			return created;
		}

		internal static TemperatureGrid GridForThing(Thing thing, Map map = null)
		{
			map ??= thing?.Map;
			if (map == null)
			{
				return null;
			}

			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return GetTemperatureGrid(map);
			}

			var floor = thing != null ? LogicalFloorsBridge.FloorOf(thing) : 0;
			return GetOrCreateFloor(map, floor);
		}

		internal static void DisposeMap(int mapId)
		{
			temperatureGrids.TryRemove(mapId, out _);
			if (floorTemperatureGrids.IsEmpty)
			{
				return;
			}

			List<long> remove = null;
			foreach (var key in floorTemperatureGrids.Keys)
			{
				if ((int)(key >> 32) != mapId)
				{
					continue;
				}

				remove ??= new List<long>();
				remove.Add(key);
			}

			if (remove == null)
			{
				return;
			}

			for (var i = 0; i < remove.Count; i++)
			{
				floorTemperatureGrids.TryRemove(remove[i], out _);
			}
		}

		/// <summary>
		/// Snapshot this floor's roofs and outdoor temperature, then run the normal prep.
		/// The async pass reads the snapshot so it does not pick up another floor's roof
		/// after the scope ends. The non-floor path never calls this.
		/// 이 층의 지붕과 실외 온도를 찍어 둔 뒤 기존 준비 작업을 실행합니다.
		/// 비동기 계산은 스코프가 끝난 뒤에도 다른 층 지붕을 읽지 않도록 이 스냅샷을 씁니다.
		/// 층 경로가 아니면 호출되지 않습니다.
		/// </summary>
		internal void PreSimulationTickForFloor()
		{
			SnapshotFloorEnvironment();
			_holdFloorSnapshot = true;
			try
			{
				PreSimulationTick();
			}
			finally
			{
				_holdFloorSnapshot = false;
			}
		}

		internal static void PrepareLogicalFloorGrids(TemperatureGrid primary)
		{
			var map = primary.Map;
			var floors = LogicalFloorsBridge.FloorsOf(map);
			for (var i = 0; i < floors.Length; i++)
			{
				var floor = floors[i];
				using (LogicalFloorsBridge.Enter(map, floor))
				using (LogicalFloorsBridge.UseFloorFields(map, floor))
				{
					var grid = GetOrCreateFloor(map, floor);
					grid?.PreSimulationTickForFloor();
				}
			}
		}

		internal static void RunLogicalFloorAsync(TemperatureGrid primary, List<System.Threading.Tasks.Task> tasks)
		{
			var map = primary.Map;
			var floors = LogicalFloorsBridge.FloorsOf(map);
			for (var i = 0; i < floors.Length; i++)
			{
				var grid = GetOrCreateFloor(map, floors[i]);
				if (grid != null)
				{
					tasks.Add(grid.AsyncSimulationTick());
				}
			}
		}

		internal static void ExposeLogicalFloors(Map map)
		{
			List<int> floorIds = null;
			if (Scribe.mode == LoadSaveMode.Saving && LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				floorIds = new List<int>();
				var floors = LogicalFloorsBridge.FloorsOf(map);
				for (var i = 0; i < floors.Length; i++)
				{
					if (floors[i] != 0)
					{
						floorIds.Add(floors[i]);
					}
				}
			}

			Scribe_Collections.Look(ref floorIds, "logicalFloorIds", LookMode.Value);
			if (floorIds == null)
			{
				return;
			}

			for (var i = 0; i < floorIds.Count; i++)
			{
				var floor = floorIds[i];
				if (floor == 0)
				{
					continue;
				}

				var floorGrid = GetOrCreateFloor(map, floor);
				Scribe_Deep.Look(ref floorGrid, "logicalFloorGrid" + floor, map);
			}
		}

		internal void FinalizeLogicalFloors()
		{
			var floors = LogicalFloorsBridge.FloorsOf(_map);
			for (var i = 0; i < floors.Length; i++)
			{
				var floor = floors[i];
				using (LogicalFloorsBridge.Enter(_map, floor))
				using (LogicalFloorsBridge.UseFloorFields(_map, floor))
				{
					GetOrCreateFloor(_map, floor)?.OnFinalizeInit();
				}
			}
		}

		private void SnapshotFloorEnvironment()
		{
			var count = _temperatures1.Length;
			if (_roofKinds == null || _roofKinds.Length != count)
			{
				_roofKinds = new byte[count];
			}

			var roofGrid = _map.roofGrid;
			for (var i = 0; i < count; i++)
			{
				var roof = roofGrid.RoofAt(i);
				if (roof == null)
				{
					_roofKinds[i] = 0;
				}
				else
				{
					_roofKinds[i] = roof.isThickRoof ? (byte)2 : (byte)1;
				}
			}

			_capturedOutdoorTemp = EffectiveOutdoorTemperature;
			_hasFloorSnapshot = true;
		}

		private void ClearFloorSnapshot()
		{
			_hasFloorSnapshot = false;
		}
	}
}
