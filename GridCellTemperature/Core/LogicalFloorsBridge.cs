using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	/// <summary>
	/// Optional bridge to dd.Logical Floors. When that mod is absent, or the map has no
	/// floor above/below ground, every method reports "not in use" and callers keep the
	/// original single-grid temperature algorithm.
	/// dd.Logical Floors 선택 연동입니다. 모드가 없거나 맵에 지상 외 층이 없으면
	/// "미사용"으로 보고, 호출부는 기존 단일 그리드 온도 계산을 그대로 탑니다.
	/// </summary>
	public static class LogicalFloorsBridge
	{
		private static int _bindState;
		private static bool _logged;

		private static Func<object> _getFrame;
		private static Func<object, Map> _frameMap;
		private static Func<object, int> _effectiveFloor;
		private static Func<Thing, int> _floorOf;
		private static Func<Map, int, IntVec3, int> _cellFloor;
		private static Func<Map, int[]> _floorsOf;
		private static Func<Map, int, IDisposable> _enter;
		private static Func<Map, int> _viewFloor;
		private static Func<Map, int> _structureRevision;
		private static MethodInfo _manager;
		private static readonly Dictionary<(Type, string), Func<Map, int, object>> _managerGetters = new();
		private static bool _eventsHooked;

		[ThreadStatic]
		public static bool SampleViewFloor;

		private static int _useMapId = int.MinValue;
		private static int _useFrame = int.MinValue;
		private static bool _useValue;

		private static int _floorsMapId = int.MinValue;
		private static int[] _floorsCache;
		private static int _floorsRevision = int.MinValue;

		private static int _bundleMapId = int.MinValue;
		private static int _bundleFloor = int.MinValue;
		private static int _bundleRevision = int.MinValue;
		private static FloorManagers _bundle;

		private static int _fogMapId = int.MinValue;
		private static int _fogFrame = int.MinValue;
		private static int _fogView = int.MinValue;
		private static FogGrid _fogGrid;

		private static int _resMapId = int.MinValue;
		private static object _resFrame;
		private static int _resView = int.MinValue;
		private static int _resFloor;

		private struct FloorManagers
		{
			public RegionGrid Regions;
			public RoofGrid Roof;
			public ThingGrid Things;
			public EdificeGrid Edifice;
			public TerrainGrid Terrain;
			public RegionAndRoomUpdater Updater;
			public RegionDirtyer Dirtyer;
			public RegionMaker Maker;
			public RegionLinkDatabase Links;
			public FogGrid Fog;
		}

		public static bool IsModLoaded => Ensure();

		public static bool IsModActive =>
			ModLister.GetActiveModWithIdentifier("moont.dd.logicalfloors", true) != null;

		/// <summary>
		/// Scope a building's own work (heat output, ambient read) to the floor it stands on.
		/// Returns null when the map is not in per-floor mode, so the original path is untouched.
		/// 건물의 작업(열 배출, 주변 온도 읽기)을 그 건물이 있는 층으로 맞춥니다.
		/// 층별 모드가 아니면 null을 돌려 기존 경로를 건드리지 않습니다.
		/// </summary>
		public static IDisposable EnterThingFloor(Thing thing)
		{
			var map = thing?.MapHeld;
			if (map == null || !UsePerFloorTemperature(map))
			{
				return null;
			}

			return Enter(map, FloorOf(thing));
		}

		/// <summary>
		/// True only when Logical Floors is loaded and this map actually has another floor.
		/// A ground-only map keeps the original algorithm even if the mod is enabled.
		/// Logical Floors가 켜져 있고 이 맵에 다른 층이 있을 때만 true입니다.
		/// 모드가 켜져 있어도 지상만 있는 맵은 기존 알고리즘을 유지합니다.
		/// </summary>
		public static bool UsePerFloorTemperature(Map map)
		{
			if (map == null || !Ensure())
			{
				return false;
			}

			// Loading a save runs in one frame. Logical Floors' floor list may not be read yet
			// when the map's components load, so a cached "no floors" would carry into FinalizeInit.
			// 세이브 로드는 한 프레임 안에서 돕니다. 맵 구성 요소를 읽을 때는 층 목록이 아직
			// 없을 수 있어, 캐시된 "층 없음"이 FinalizeInit까지 이어집니다.
			if (Scribe.mode != LoadSaveMode.Inactive)
			{
				return HasUpperOrLowerFloor(map);
			}

			var frame = UnityEngine.Time.frameCount;
			if (_useMapId == map.uniqueID && _useFrame == frame)
			{
				return _useValue;
			}

			_useMapId = map.uniqueID;
			_useFrame = frame;
			_useValue = HasUpperOrLowerFloor(map);

			if (_useValue && !_logged)
			{
				_logged = true;
				Mod.Log("dd.Logical Floors가 켜져 있어 층 타일이 있는 층마다 온도를 따로 계산합니다.");
			}

			return _useValue;
		}

		private static bool HasUpperOrLowerFloor(Map map)
		{
			var floors = FloorsOf(map);
			for (var i = 0; i < floors.Length; i++)
			{
				if (floors[i] != 0)
				{
					return true;
				}
			}

			return false;
		}

		/// <summary>
		/// Floor a scoped call is on, otherwise the floor currently being viewed.
		/// 스코프 안이면 그 층, 아니면 지금 보고 있는 층입니다.
		/// </summary>
		public static int ResolveFloor(Map map)
		{
			if (map == null || !Ensure())
			{
				return 0;
			}

			var frame = _getFrame();
			if (frame != null && _frameMap(frame) == map)
			{
				if (_resMapId == map.uniqueID && ReferenceEquals(_resFrame, frame))
				{
					return _resFloor;
				}

				_resMapId = map.uniqueID;
				_resFrame = frame;
				_resView = int.MinValue;
				_resFloor = _effectiveFloor(frame);
				return _resFloor;
			}

			var view = ViewFloor(map);
			if (_resMapId == map.uniqueID && _resFrame == null && _resView == view)
			{
				return _resFloor;
			}

			_resMapId = map.uniqueID;
			_resFrame = null;
			_resView = view;
			_resFloor = view;
			return view;
		}

		public static int FloorOf(Thing thing)
		{
			if (thing == null || !Ensure())
			{
				return 0;
			}

			try
			{
				return _floorOf(thing);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return 0;
			}
		}

		/// <summary>
		/// Floor that actually has a tile at this cell, at or below <paramref name="preferred"/>.
		/// Ground cells always stay on the ground. An upper cell with no floor tile falls
		/// through to the floor that does.
		/// 이 칸에 실제로 바닥 타일이 있는 층입니다. preferred 층부터 아래로 찾습니다.
		/// 지상은 항상 지상이고, 위층 타일이 없는 칸은 타일이 있는 아래층으로 내려갑니다.
		/// </summary>
		public static int CellFloor(Map map, int preferred, IntVec3 cell)
		{
			if (map == null || !Ensure())
			{
				return preferred;
			}

			try
			{
				return _cellFloor(map, preferred, cell);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return preferred;
			}
		}

		public static int[] FloorsOf(Map map)
		{
			if (map == null || !Ensure())
			{
				return new[] { 0 };
			}

			try
			{
				// SDK: GetFloors allocates a fresh array each call; cache until StructureChanged.
				var revision = _structureRevision != null ? _structureRevision(map) : int.MinValue;
				if (_floorsMapId == map.uniqueID && _floorsCache != null
				    && (_structureRevision == null || _floorsRevision == revision))
				{
					return _floorsCache;
				}

				var floors = _floorsOf(map);
				if (floors == null || floors.Length == 0)
				{
					floors = new[] { 0 };
				}

				_floorsMapId = map.uniqueID;
				_floorsRevision = revision;
				_floorsCache = floors;
				return floors;
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return new[] { 0 };
			}
		}

		/// <summary>
		/// Region grid for this floor without swapping map fields. Prefer this for room walks.
		/// 맵 필드를 갈아 끼우지 않고 이 층의 구역 격자를 읽습니다. 방 순회에 씁니다.
		/// </summary>
		public static RegionGrid RegionGridFor(Map map, int floor)
		{
			if (map == null || !Ensure() || !UsePerFloorTemperature(map))
			{
				return map?.regionGrid;
			}

			return ResolveManagers(map, floor).Regions ?? map.regionGrid;
		}

		internal static bool EnvironmentRegionsNeedRefresh(Map map, int floor)
		{
			var managers = ResolveManagers(map, floor);
			var updater = managers.Updater;
			if (updater == null || ReferenceEquals(updater, map.regionAndRoomUpdater))
			{
				return false;
			}

			return managers.Dirtyer != null && managers.Dirtyer.AnyDirty;
		}

		/// <summary>
		/// Roof grid for this floor without swapping map fields.
		/// 맵 필드를 갈아 끼우지 않고 이 층의 지붕 격자를 읽습니다.
		/// </summary>
		public static RoofGrid RoofGridFor(Map map, int floor)
		{
			if (map == null || !Ensure() || !UsePerFloorTemperature(map))
			{
				return map?.roofGrid;
			}

			return ResolveManagers(map, floor).Roof ?? map.roofGrid;
		}

		/// <summary>
		/// Thing grid for this floor without swapping map fields.
		/// 맵 필드를 갈아 끼우지 않고 이 층의 물건 격자를 읽습니다.
		/// </summary>
		public static ThingGrid ThingGridFor(Map map, int floor)
		{
			if (map == null || !Ensure() || !UsePerFloorTemperature(map))
			{
				return map?.thingGrid;
			}

			return ResolveManagers(map, floor).Things ?? map.thingGrid;
		}

		/// <summary>
		/// Points the map's room, roof, thing, wall and terrain lists at this floor, then restores them.
		/// FloorScope only sets the current floor; it does not replace those fields.
		/// Region rebuild needs the walls and terrain, not only the room list.
		/// 맵의 방, 지붕, 물건, 벽, 지형 목록을 이 층으로 돌렸다가 되돌립니다.
		/// FloorScope는 현재 층만 바꿀 뿐 이 필드를 갈아 끼우지 않습니다.
		/// 방을 다시 만들 때는 방 목록뿐 아니라 벽과 지형도 필요합니다.
		/// </summary>
		public static IDisposable UseFloorFields(Map map, int floor)
		{
			if (map == null || !Ensure())
			{
				return EmptyScope.Instance;
			}

			return new FloorFieldScope(map, floor);
		}

		public static IDisposable Enter(Map map, int floor)
		{
			if (map == null || !Ensure())
			{
				return EmptyScope.Instance;
			}

			try
			{
				return _enter(map, floor) ?? EmptyScope.Instance;
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return EmptyScope.Instance;
			}
		}

		/// <summary>
		/// Rooms reachable from this region grid's cells. RegionGrid.AllRooms is filled by
		/// whichever grid map.regionGrid pointed to when the room was made, so an upper room
		/// made while the ground grid was current is listed on the ground and missing here.
		/// 이 구역 격자의 칸에서 찾은 방들입니다. RegionGrid.AllRooms는 방이 만들어질 때
		/// map.regionGrid가 가리키던 격자에 등록되므로, 지상 격자가 현재일 때 만들어진 위층 방은
		/// 지상 목록에 들어가고 여기서는 빠집니다.
		/// </summary>
		public static void CollectRooms(RegionGrid grid, List<Room> rooms, HashSet<Room> seen)
		{
			rooms.Clear();
			seen.Clear();
			var direct = RawRegions(grid);
			if (direct == null)
			{
				return;
			}

			Region last = null;
			for (var i = 0; i < direct.Length; i++)
			{
				var region = direct[i];
				if (region == null || region == last)
				{
					continue;
				}

				last = region;
				if (!region.valid || (region.type & RegionType.Set_Passable) == 0)
				{
					continue;
				}

				var room = region.Room;
				if (room != null && !room.Dereferenced && seen.Add(room))
				{
					rooms.Add(room);
				}
			}
		}

		private static bool HasAnyRoom(RegionGrid grid)
		{
			var direct = RawRegions(grid);
			if (direct == null)
			{
				return false;
			}

			for (var i = 0; i < direct.Length; i++)
			{
				var region = direct[i];
				if (region != null && region.valid && (region.type & RegionType.Set_Passable) != 0 && region.Room != null)
				{
					return true;
				}
			}

			return false;
		}

		private static readonly AccessTools.FieldRef<RegionGrid, Region[]> RegionArray =
			AccessTools.FieldRefAccess<RegionGrid, Region[]>("regionGrid");

		private static readonly AccessTools.FieldRef<RegionAndRoomUpdater, bool> UpdaterInitialized =
			AccessTools.FieldRefAccess<RegionAndRoomUpdater, bool>("initialized");

		/// <summary>
		/// The region array without DirectGrid. DirectGrid tries a rebuild through
		/// map.regionAndRoomUpdater and warns when a floor's updater is disabled.
		/// DirectGrid 없이 구역 배열을 읽습니다. DirectGrid는 map.regionAndRoomUpdater로
		/// 다시 만들기를 시도하고, 층 갱신기가 꺼져 있으면 경고를 냅니다.
		/// </summary>
		private static Region[] RawRegions(RegionGrid grid)
		{
			return grid == null ? null : RegionArray(grid);
		}

		/// <summary>
		/// Dev readout of the region grid the temperature grid reads rooms from: cells with a
		/// region, valid, passable, with a room, distinct rooms, and the updater state.
		/// Without per-floor mode this is the map's own region grid.
		/// 온도 그리드가 방을 읽는 구역 격자의 개발자 표시입니다. 구역이 있는 칸, 유효, 통행 가능,
		/// 방 있음, 방 개수, 갱신기 상태를 보여 줍니다. 층별 모드가 아니면 맵 자체의 구역 격자입니다.
		/// </summary>
		public static string RegionReport(Map map, int floor)
		{
			if (map == null)
			{
				return "-";
			}

			RegionGrid grid;
			RegionAndRoomUpdater updater;
			RegionDirtyer dirtyer;
			if (UsePerFloorTemperature(map))
			{
				var managers = ResolveManagers(map, floor);
				grid = managers.Regions;
				updater = managers.Updater;
				dirtyer = managers.Dirtyer;
			}
			else
			{
				grid = map.regionGrid;
				updater = map.regionAndRoomUpdater;
				dirtyer = map.regionDirtyer;
			}

			var direct = RawRegions(grid);
			int withRegion = 0, valid = 0, passable = 0, withRoom = 0;
			var rooms = new HashSet<Room>();
			if (direct != null)
			{
				for (var i = 0; i < direct.Length; i++)
				{
					var region = direct[i];
					if (region == null)
					{
						continue;
					}

					withRegion++;
					if (!region.valid)
					{
						continue;
					}

					valid++;
					if ((region.type & RegionType.Set_Passable) == 0)
					{
						continue;
					}

					passable++;
					var room = region.Room;
					if (room != null)
					{
						withRoom++;
						rooms.Add(room);
					}
				}
			}

			return string.Format(
				"GridCellTemperature.DevRegionLine".Translate().RawText,
				withRegion,
				valid,
				passable,
				withRoom,
				rooms.Count,
				updater == null ? "-" : updater.Enabled ? "on" : "off",
				updater == null ? "-" : UpdaterInitialized(updater) ? "y" : "n",
				dirtyer == null ? "-" : dirtyer.AnyDirty ? "y" : "n");
		}

		/// <summary>
		/// Logical Floors only: the floor this grid simulates, the floor on screen, whether
		/// per-floor mode is on, and whether this floor's region grid is the one map.regionGrid
		/// points to right now.
		/// Logical Floors 전용입니다. 이 그리드가 계산하는 층, 화면의 층, 층별 모드 여부,
		/// 이 층 구역 격자가 지금 map.regionGrid와 같은지를 보여 줍니다.
		/// </summary>
		public static string FloorReport(Map map, int floor)
		{
			if (map == null || !Ensure())
			{
				return "-";
			}

			var grid = ResolveManagers(map, floor).Regions;
			return string.Format(
				"GridCellTemperature.DevFloorLine".Translate().RawText,
				floor,
				ViewFloor(map),
				UsePerFloorTemperature(map) ? "on" : "off",
				grid == null ? "-" : ReferenceEquals(grid, map.regionGrid) ? "y" : "n");
		}

		public static string TerrainName(Map map, int floor, IntVec3 cell)
		{
			if (map == null || !cell.InBounds(map))
			{
				return "-";
			}

			var grid = (Ensure() ? ResolveManagers(map, floor).Terrain : null) ?? map.terrainGrid;
			return grid?.TerrainAt(cell)?.defName ?? "-";
		}

		public static int ViewFloor(Map map)
		{
			if (map == null || !Ensure())
			{
				return 0;
			}

			try
			{
				return _viewFloor(map);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return 0;
			}
		}

		private static int _roomsMap = int.MinValue;
		private static int _roomsFloor = int.MinValue;
		private static int _roomsFrame = int.MinValue;
		private static int _builtMap = int.MinValue;
		private static int _builtFloor = int.MinValue;
		private static bool _builtOk;

		/// <summary>
		/// Room already stored on this floor. Does not rebuild. Logical Floors fills these
		/// rooms while that floor is on screen; rebuilding them again from a disabled updater
		/// wipes the indoor rooms and every vent side comes back outdoors.
		/// 이 층에 이미 들어 있는 방입니다. 다시 만들지 않습니다. 켜진 화면의 방은
		/// Logical Floors가 채워 두는데, 꺼진 갱신기로 다시 만들면 실내 방이 지워지고
		/// 환풍구 양쪽이 전부 실외가 됩니다.
		/// </summary>
		public static Room ExistingRoom(Map map, int floor, IntVec3 cell)
		{
			if (map == null || !cell.InBounds(map))
			{
				return null;
			}

			if (!UsePerFloorTemperature(map))
			{
				return cell.GetRoom(map);
			}

			var regions = ResolveManagers(map, floor).Regions;
			if (regions == null)
			{
				return null;
			}

			var region = regions.GetValidRegionAt_NoRebuild(cell);
			if (region == null || !region.valid || (region.type & RegionType.Set_Passable) == 0)
			{
				return null;
			}

			var room = region.Room;
			if (room == null || room.Dereferenced)
			{
				return null;
			}

			return room;
		}

		/// <summary>
		/// Fog on the floor being viewed. The map's own fog grid is the ground, so an explored
		/// upper room stays hidden on the temperature overlay when the ground cell is still fogged.
		/// 보고 있는 층의 안개입니다. 맵 안개 격자는 지상이라, 지상 칸이 안개면
		/// 이미 밝힌 위층도 온도 표시에서 빠집니다.
		/// </summary>
		public static bool IsViewFogged(Map map, int index)
		{
			if (map?.fogGrid == null)
			{
				return false;
			}

			if (!UsePerFloorTemperature(map))
			{
				return map.fogGrid.IsFogged(index);
			}

			var frame = UnityEngine.Time.frameCount;
			var view = ViewFloor(map);
			if (_fogMapId != map.uniqueID || _fogFrame != frame || _fogView != view)
			{
				_fogMapId = map.uniqueID;
				_fogFrame = frame;
				_fogView = view;
				_fogGrid = ResolveManagers(map, view).Fog ?? map.fogGrid;
			}

			return (_fogGrid ?? map.fogGrid).IsFogged(index);
		}

		/// <summary>
		/// Rebuild this floor only when it has no rooms yet, or Logical Floors marked cells dirty.
		/// An upper floor's rooms are often already on its region grid. Rebuilding from the
		/// floor updater while that updater is still disabled logs the warning and replaces
		/// those rooms with one outdoors.
		/// 방이 아직 없거나, Logical Floors가 칸을 더럽혀 둔 경우에만 다시 만듭니다.
		/// 위층 방은 그 층 구역에 이미 있는 경우가 많습니다. 꺼져 있는 층 갱신기로
		/// 다시 만들면 경고가 나고, 그 방들이 실외 하나로 바뀝니다.
		/// </summary>
		public static void RefreshRegions(Map map, int floor)
		{
			if (map == null || !Ensure() || Scribe.mode != LoadSaveMode.Inactive)
			{
				return;
			}

			var frame = UnityEngine.Time.frameCount;
			if (_roomsMap == map.uniqueID && _roomsFloor == floor && _roomsFrame == frame)
			{
				return;
			}

			_roomsMap = map.uniqueID;
			_roomsFloor = floor;
			_roomsFrame = frame;

			var managers = ResolveManagers(map, floor);
			var updater = managers.Updater;
			if (updater == null)
			{
				return;
			}

			var regions = managers.Regions;
			var dirtyer = managers.Dirtyer;
			var hasRooms = HasAnyRoom(regions);
			var dirty = dirtyer != null && dirtyer.AnyDirty;
			if (hasRooms && !dirty)
			{
				return;
			}

			if (!hasRooms && !dirty && _builtOk && _builtMap == map.uniqueID && _builtFloor == floor)
			{
				return;
			}

			// GetValidRegionAt reads map.regionAndRoomUpdater. UseFloorFields has to be active
			// so that field is this floor's updater, and the updater has to be enabled or the
			// rebuild logs and leaves the cells without a room.
			// GetValidRegionAt은 map.regionAndRoomUpdater를 읽습니다. UseFloorFields로 그
			// 필드를 이 층 갱신기에 맞춰 두고, 꺼져 있으면 경고만 남고 방이 생기지 않습니다.
			using var fields = UseFloorFields(map, floor);
			var wasEnabled = updater.Enabled;
			if (!wasEnabled)
			{
				updater.Enabled = true;
			}

			try
			{
				if (!hasRooms)
				{
					updater.RebuildAllRegionsAndRooms();
				}
				else
				{
					updater.TryRebuildDirtyRegionsAndRooms();
				}
			}
			finally
			{
				if (!wasEnabled)
				{
					updater.Enabled = false;
				}
			}

			_builtMap = map.uniqueID;
			_builtFloor = floor;
			_builtOk = true;
		}

		/// <summary>
		/// Room at this cell on a specific floor. Reads the floor's existing rooms first.
		/// Without that, GetRoom follows the ground region grid and an indoor upper room
		/// comes back null or outdoors.
		/// 이 칸의 그 층 방입니다. 그 층에 있는 방을 먼저 읽습니다. 그렇게 하지 않으면
		/// GetRoom이 지상 구역을 따라가서 위층 실내가 없거나 실외로 나옵니다.
		/// </summary>
		public static Room RoomOnFloor(Map map, int floor, IntVec3 cell)
		{
			var existing = ExistingRoom(map, floor, cell);
			if (existing != null || map == null || !cell.InBounds(map) || !UsePerFloorTemperature(map))
			{
				return existing;
			}

			using (Enter(map, floor))
			using (UseFloorFields(map, floor))
			{
				RefreshRegions(map, floor);
				return ExistingRoom(map, floor, cell);
			}
		}

		private static bool Ensure()
		{
			if (_bindState == 2)
			{
				return true;
			}

			if (_bindState == 1)
			{
				return false;
			}

			try
			{
				Bind();
				_bindState = 2;
				return true;
			}
			catch (Exception e)
			{
				_bindState = 1;
				Mod.Warning("dd.Logical Floors 연동을 건너뜁니다. 기존 온도 계산을 사용합니다. " + e.Message);
				return false;
			}
		}

		private static void Bind()
		{
			var contextType = AccessTools.TypeByName("LogicalFloors.FloorContext");
			var frameType = AccessTools.TypeByName("LogicalFloors.FloorFrame");
			var floorsType = AccessTools.TypeByName("LogicalFloors.Floors");
			var apiType = AccessTools.TypeByName("LogicalFloors.API.FloorApi");
			if (contextType == null || frameType == null || floorsType == null || apiType == null)
			{
				throw new InvalidOperationException("Logical Floors types were not found.");
			}

			var frameGetter = AccessTools.PropertyGetter(contextType, "Frame");
			var effective = AccessTools.PropertyGetter(frameType, "EffectiveFloor");
			var mapField = AccessTools.Field(frameType, "Map");
			var floorOf = AccessTools.Method(floorsType, "Of", new[] { typeof(Thing) });
			var cellFloor = AccessTools.Method(floorsType, "CellFloor", new[] { typeof(Map), typeof(int), typeof(IntVec3) });
			var getFloors = AccessTools.Method(apiType, "GetFloors", new[] { typeof(Map) });
			var enter = AccessTools.Method(apiType, "EnterFloor", new[] { typeof(Map), typeof(int) });
			var viewFloor = AccessTools.Method(apiType, "GetViewFloor", new[] { typeof(Map) });
			var structureRevision = AccessTools.Method(apiType, "GetStructureRevision", new[] { typeof(Map) });
			var navigation = AccessTools.TypeByName("LogicalFloors.FloorNavigation");
			_manager = navigation == null ? null : AccessTools.Method(navigation, "Manager");
			if (frameGetter == null || effective == null || mapField == null || floorOf == null
			    || cellFloor == null || getFloors == null || enter == null || viewFloor == null || _manager == null)
			{
				throw new InvalidOperationException("Logical Floors temperature API was not recognized.");
			}

			_getFrame = CreateStaticCallAsObject(frameGetter);
			_frameMap = instance => (Map)mapField.GetValue(instance);
			_effectiveFloor = CreateOpenIntCall(effective);
			_floorOf = (Func<Thing, int>)Delegate.CreateDelegate(typeof(Func<Thing, int>), floorOf);
			_cellFloor = (Func<Map, int, IntVec3, int>)Delegate.CreateDelegate(typeof(Func<Map, int, IntVec3, int>), cellFloor);
			_floorsOf = (Func<Map, int[]>)Delegate.CreateDelegate(typeof(Func<Map, int[]>), getFloors);
			_enter = (Func<Map, int, IDisposable>)Delegate.CreateDelegate(typeof(Func<Map, int, IDisposable>), enter);
			_viewFloor = (Func<Map, int>)Delegate.CreateDelegate(typeof(Func<Map, int>), viewFloor);
			if (structureRevision != null)
			{
				_structureRevision = (Func<Map, int>)Delegate.CreateDelegate(typeof(Func<Map, int>), structureRevision);
			}

			HookFloorEvents();
		}

		/// <summary>
		/// SDK FloorEvents: drop floor-list and manager caches when structure or floors change.
		/// SDK FloorEvents: 구조/층 변경 시 층 목록과 매니저 캐시를 버립니다.
		/// </summary>
		private static void HookFloorEvents()
		{
			if (_eventsHooked)
			{
				return;
			}

			var eventsType = AccessTools.TypeByName("LogicalFloors.API.FloorEvents");
			if (eventsType == null)
			{
				return;
			}

			try
			{
				SubscribeMapEvent(eventsType, "StructureChanged", nameof(OnFloorMapInvalidated));
				SubscribeMapEvent(eventsType, "MapRemoved", nameof(OnFloorMapInvalidated));
				SubscribeMapFloorEvent(eventsType, "FloorCreated", nameof(OnFloorIdInvalidated));
				SubscribeMapFloorEvent(eventsType, "FloorDeleted", nameof(OnFloorIdInvalidated));
				_eventsHooked = true;
			}
			catch (Exception e)
			{
				Mod.Warning("Logical Floors event cache hooks were skipped: " + e.Message);
			}
		}

		private static void SubscribeMapEvent(Type eventsType, string eventName, string handlerName)
		{
			var evt = eventsType.GetEvent(eventName, BindingFlags.Public | BindingFlags.Static);
			var handler = AccessTools.Method(typeof(LogicalFloorsBridge), handlerName);
			if (evt == null || handler == null)
			{
				return;
			}

			evt.AddEventHandler(null, Delegate.CreateDelegate(evt.EventHandlerType, handler));
		}

		private static void SubscribeMapFloorEvent(Type eventsType, string eventName, string handlerName)
		{
			var evt = eventsType.GetEvent(eventName, BindingFlags.Public | BindingFlags.Static);
			var handler = AccessTools.Method(typeof(LogicalFloorsBridge), handlerName);
			if (evt == null || handler == null)
			{
				return;
			}

			evt.AddEventHandler(null, Delegate.CreateDelegate(evt.EventHandlerType, handler));
		}

		private static void OnFloorMapInvalidated(Map map) => InvalidateFloorCaches(map);

		private static void OnFloorIdInvalidated(Map map, int _) => InvalidateFloorCaches(map);

		private static void InvalidateFloorCaches(Map map)
		{
			if (map == null)
			{
				TemperatureGrid.InvalidateAllEnvironments();
				_floorsMapId = int.MinValue;
				_floorsCache = null;
				_bundleMapId = int.MinValue;
				_useMapId = int.MinValue;
				_fogMapId = int.MinValue;
				return;
			}

			TemperatureGrid.InvalidateEnvironment(map);
			TemperatureGrid.InvalidateDiffusion(map);

			if (_floorsMapId == map.uniqueID)
			{
				_floorsMapId = int.MinValue;
				_floorsCache = null;
			}

			if (_bundleMapId == map.uniqueID)
			{
				_bundleMapId = int.MinValue;
			}

			if (_useMapId == map.uniqueID)
			{
				_useMapId = int.MinValue;
			}

			if (_fogMapId == map.uniqueID)
			{
				_fogMapId = int.MinValue;
			}
		}

		private static Func<object> CreateStaticCallAsObject(MethodInfo method)
		{
			var dynamic = new DynamicMethod("GctLf_" + method.Name, typeof(object), Type.EmptyTypes, typeof(LogicalFloorsBridge).Module, skipVisibility: true);
			var il = dynamic.GetILGenerator();
			il.Emit(OpCodes.Call, method);
			il.Emit(OpCodes.Ret);
			return (Func<object>)dynamic.CreateDelegate(typeof(Func<object>));
		}

		private static Func<object, int> CreateOpenIntCall(MethodInfo method)
		{
			var dynamic = new DynamicMethod("GctLf_" + method.Name, typeof(int), new[] { typeof(object) }, typeof(LogicalFloorsBridge).Module, skipVisibility: true);
			var il = dynamic.GetILGenerator();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Castclass, method.DeclaringType);
			il.Emit(OpCodes.Call, method);
			il.Emit(OpCodes.Ret);
			return (Func<object, int>)dynamic.CreateDelegate(typeof(Func<object, int>));
		}

		private static FloorManagers ResolveManagers(Map map, int floor)
		{
			var revision = _structureRevision != null ? _structureRevision(map) : int.MinValue;
			if (_bundleMapId == map.uniqueID && _bundleFloor == floor
			    && (_structureRevision == null || _bundleRevision == revision))
			{
				return _bundle;
			}

			_bundle = new FloorManagers
			{
				Regions = TryManager<RegionGrid>(map, floor, "regionGrid"),
				Roof = TryManager<RoofGrid>(map, floor, "roofGrid"),
				Things = TryManager<ThingGrid>(map, floor, "thingGrid"),
				Edifice = TryManager<EdificeGrid>(map, floor, "edificeGrid"),
				Terrain = TryManager<TerrainGrid>(map, floor, "terrainGrid"),
				Updater = TryManager<RegionAndRoomUpdater>(map, floor, "regionAndRoomUpdater"),
				Dirtyer = TryManager<RegionDirtyer>(map, floor, "regionDirtyer"),
				Maker = TryManager<RegionMaker>(map, floor, "regionMaker"),
				Links = TryManager<RegionLinkDatabase>(map, floor, "regionLinkDatabase"),
				Fog = TryManager<FogGrid>(map, floor, "fogGrid"),
			};
			_bundleMapId = map.uniqueID;
			_bundleFloor = floor;
			_bundleRevision = revision;
			return _bundle;
		}

		private static T TryManager<T>(Map map, int floor, string field) where T : class
		{
			try
			{
				var key = (typeof(T), field);
				if (!_managerGetters.TryGetValue(key, out var getter))
				{
					var closed = _manager.MakeGenericMethod(typeof(T));
					var typed = (Func<Map, int, string, T>)Delegate.CreateDelegate(
						typeof(Func<Map, int, string, T>), closed);
					var captured = field;
					getter = (m, f) => typed(m, f, captured);
					_managerGetters[key] = getter;
				}

				return getter(map, floor) as T;
			}
			catch (Exception e)
			{
				Mod.Warning("Logical Floors field '" + field + "' was not available. " + e.Message);
				return null;
			}
		}

		private sealed class FloorFieldScope : IDisposable
		{
			private readonly Map _map;
			private readonly RegionGrid _regions;
			private readonly RoofGrid _roof;
			private readonly ThingGrid _things;
			private readonly EdificeGrid _edifice;
			private readonly TerrainGrid _terrain;
			private readonly RegionAndRoomUpdater _updater;
			private readonly RegionDirtyer _dirtyer;
			private readonly RegionMaker _maker;
			private readonly RegionLinkDatabase _links;

			public FloorFieldScope(Map map, int floor)
			{
				_map = map;
				// Resolve every manager once per structure revision, then swap map fields.
				// listerThings is not a per-floor field. Room rebuild also reads regionAndRoomUpdater.
				// 구조 리비전마다 매니저를 한 번만 풀고 맵 필드를 갈아 끼웁니다.
				// listerThings는 층별 필드가 아닙니다. 방 갱신은 regionAndRoomUpdater도 읽습니다.
				var managers = ResolveManagers(map, floor);
				_regions = Swap(map.regionGrid, managers.Regions, value => map.regionGrid = value);
				_roof = Swap(map.roofGrid, managers.Roof, value => map.roofGrid = value);
				_things = Swap(map.thingGrid, managers.Things, value => map.thingGrid = value);
				_edifice = Swap(map.edificeGrid, managers.Edifice, value => map.edificeGrid = value);
				_terrain = Swap(map.terrainGrid, managers.Terrain, value => map.terrainGrid = value);
				_updater = Swap(map.regionAndRoomUpdater, managers.Updater, value => map.regionAndRoomUpdater = value);
				_dirtyer = Swap(map.regionDirtyer, managers.Dirtyer, value => map.regionDirtyer = value);
				_maker = Swap(map.regionMaker, managers.Maker, value => map.regionMaker = value);
				_links = Swap(map.regionLinkDatabase, managers.Links, value => map.regionLinkDatabase = value);
			}

			public void Dispose()
			{
				if (_regions != null)
				{
					_map.regionGrid = _regions;
				}

				if (_roof != null)
				{
					_map.roofGrid = _roof;
				}

				if (_things != null)
				{
					_map.thingGrid = _things;
				}

				if (_edifice != null)
				{
					_map.edificeGrid = _edifice;
				}

				if (_terrain != null)
				{
					_map.terrainGrid = _terrain;
				}

				if (_updater != null)
				{
					_map.regionAndRoomUpdater = _updater;
				}

				if (_dirtyer != null)
				{
					_map.regionDirtyer = _dirtyer;
				}

				if (_maker != null)
				{
					_map.regionMaker = _maker;
				}

				if (_links != null)
				{
					_map.regionLinkDatabase = _links;
				}
			}

			private static T Swap<T>(T current, T next, Action<T> assign) where T : class
			{
				if (next == null || ReferenceEquals(current, next))
				{
					return null;
				}

				assign(next);
				return current;
			}
		}

		private sealed class EmptyScope : IDisposable
		{
			public static readonly EmptyScope Instance = new();

			public void Dispose()
			{
			}
		}
	}
}
