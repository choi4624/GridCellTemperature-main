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
		private int _simTicks;
		private string _regionReport;
		private int _regionReportFrame;
		private readonly List<Room> _floorRooms = new();
		private readonly HashSet<Room> _floorRoomSet = new();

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
			if (Scribe.mode != LoadSaveMode.Inactive && Scribe.mode != LoadSaveMode.Saving)
			{
				// While the map loads its tile is not set, and OutdoorTemp throws on the world grid.
				// The saved cells are read next; a floor with no saved node is seeded in FinalizeInit.
				// 맵을 읽는 중에는 타일이 아직 없어 OutdoorTemp가 월드 격자에서 예외를 냅니다.
				// 저장된 칸은 곧 읽히고, 저장 노드가 없는 층은 FinalizeInit에서 채웁니다.
				created._resetTemperatureFlag = true;
				return created;
			}

			var outdoor = map.mapTemperature.OutdoorTemp;
			for (var i = 0; i < created._temperatures1.Length; i++)
			{
				created._temperatures1[i] = outdoor;
				created._temperatures2[i] = outdoor;
			}

			created._resetTemperatureFlag = false;
			return created;
		}

		/// <summary>
		/// The map's ground grid, whatever floor is on screen. Save, load and init must use this;
		/// GetTemperatureGrid follows the view floor and would write that floor into the ground node.
		/// 화면에 어떤 층이 보이든 맵의 지상 그리드입니다. 저장, 로드, 초기화는 이것을 써야 합니다.
		/// GetTemperatureGrid는 보고 있는 층을 따라가서 그 층을 지상 노드에 써 버립니다.
		/// </summary>
		internal static TemperatureGrid PrimaryGrid(Map map)
		{
			if (map == null || !temperatureGrids.TryGetValue(map.uniqueID, out var primary))
			{
				return null;
			}

			return primary;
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
			if (temperatureGrids.TryRemove(mapId, out var disposed))
			{
				disposed.ReleaseEnvironment();
			}

			GridCellTemperature.Access.SteadyEnvironmentEffects_DoCellSteadyEffects.ForgetMap(mapId);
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
			// Rooms on this floor are only rebuilt while that floor is current. Do it before
			// the snapshot, or an enclosed upper room stays "outdoors" and its cells never join.
			// 이 층의 방은 그 층이 현재일 때만 다시 만들어집니다. 스냅샷 전에 해야
			// 닫힌 위층 방이 실외로 남고, 그 칸들이 방에 들어가지 않습니다.
			LogicalFloorsBridge.RefreshRegions(_map, _floor);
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

			NotifyOverlayTopology();
		}

		/// <summary>
		/// Overlay quads exist only for this floor's room cells. Rebuild the mesh when that
		/// set changes, otherwise a new room keeps the previous floor's colors.
		/// 오버레이 칸은 이 층의 방 칸만입니다. 그 집합이 바뀌면 메시를 다시 만들어야
		/// 새 방이 이전 층의 색으로 남지 않습니다.
		/// </summary>
		private void NotifyOverlayTopology()
		{
			var count = _indoorCellCount + _outdoorCellCount;
			if (count == _overlayRoomCells)
			{
				return;
			}

			_overlayRoomCells = count;
			_map.mapTemperature?.Drawer?.SetDirty();
		}

		internal bool IsOverlayCell(int index)
		{
			return (uint)index < (uint)_airCellGrid.Length
				&& (_airCellGrid[index] || _outdoorCellGrid[index]);
		}

		internal static bool DrawsOverlayCell(Map map, int index)
		{
			// Every cell is drawn, walls included, with that cell's own temperature, so a
			// warm corner inside a room shows as a gradient. Only the fog check decides, and it
			// reads the floor on screen. The color comes from the view floor's grid.
			// 벽을 포함한 모든 칸을 그 칸의 온도로 칠합니다. 방 안의 따뜻한 구석도 그라데이션으로
			// 보입니다. 안개만 확인하며, 화면에 보이는 층 기준입니다. 색은 보고 있는 층의 그리드에서 옵니다.
			return true;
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

				// Scribe_Deep would build a new grid through the public constructor, which
				// registers it as the map's ground grid with floor 0. Expose into this floor's grid.
				// Scribe_Deep은 공개 생성자로 새 그리드를 만들고, 그 그리드가 층 0의 지상 그리드로
				// 등록됩니다. 이 층의 그리드에 직접 읽고 씁니다.
				var floorGrid = GetOrCreateFloor(map, floor);
				if (floorGrid != null && Scribe.EnterNode("logicalFloorGrid" + floor))
				{
					try
					{
						floorGrid.ExposeData();
					}
					finally
					{
						Scribe.ExitNode();
					}
				}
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

		/// <summary>
		/// Rooms to simulate. Without Logical Floors this is the map's room list as before.
		/// With it, rooms are read from the current floor's region grid, see CollectRooms.
		/// 시뮬레이션할 방입니다. Logical Floors가 없으면 기존처럼 맵의 방 목록입니다.
		/// 있으면 현재 층의 구역 격자에서 방을 읽습니다 (CollectRooms 참고).
		/// </summary>
		private IEnumerable<Room> SimulationRooms()
		{
			if (!LogicalFloorsBridge.UsePerFloorTemperature(_map))
			{
				return _map.regionGrid.AllRooms;
			}

			// Prefer the floor's own region grid so prep works even without a field swap.
			// 필드 스왑 없이도 돌도록 그 층 구역 격자를 직접 읽습니다.
			var regions = LogicalFloorsBridge.RegionGridFor(_map, _floor) ?? _map.regionGrid;
			LogicalFloorsBridge.CollectRooms(regions, _floorRooms, _floorRoomSet);
			return _floorRooms;
		}

		private void SnapshotFloorEnvironment()
		{
			var count = _temperatures1.Length;
			if (_roofKinds == null || _roofKinds.Length != count)
			{
				_roofKinds = new byte[count];
			}

			var roofGrid = LogicalFloorsBridge.RoofGridFor(_map, _floor) ?? _map.roofGrid;
			var roofChanged = false;
			for (var i = 0; i < count; i++)
			{
				var roof = roofGrid.RoofAt(i);
				byte kind = roof == null ? (byte)0 : roof.isThickRoof ? (byte)2 : (byte)1;
				if (_roofKinds[i] != kind)
				{
					_roofKinds[i] = kind;
					roofChanged = true;
				}
			}

			if (roofChanged)
			{
				MarkDiffusionDirty();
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
