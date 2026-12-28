using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace GridCellTemperature.Core
{
	[Flags]
	internal enum EnvironmentCellFlags : byte
	{
		None = 0,
		Valid = 1,
		Roofed = 2,
		OutdoorRoom = 4
	}

	/// <summary>
	/// Stored environment state of one cell. The cell index identifies the cell, as an entity id
	/// does in an ECS; changes to the map invalidate the stored state.
	/// 셀 하나의 저장된 환경 상태입니다. 셀 인덱스가 ECS의 엔티티 ID처럼 셀을 식별하며,
	/// 맵이 바뀌면 저장된 상태를 무효화합니다.
	/// </summary>
	internal struct EnvironmentCellState
	{
		internal Room Room;
		internal TerrainDef Terrain;
		internal int Version;
		internal EnvironmentCellFlags Flags;

		internal bool IsIndoor
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => Room != null && (Flags & EnvironmentCellFlags.OutdoorRoom) == 0;
		}
	}

	internal sealed class EnvironmentRevision
	{
		internal int Topology = 1;
		internal readonly List<EnvironmentCellGrid> Grids = new();

		internal void InvalidateTopology()
		{
			if (Topology == int.MaxValue)
			{
				foreach (var grid in Grids)
				{
					Array.Clear(grid.Cells, 0, grid.Cells.Length);
				}
				Topology = 1;
				return;
			}

			Topology++;
		}

		internal void InvalidateCell(int index)
		{
			for (var i = 0; i < Grids.Count; i++)
			{
				var cells = Grids[i].Cells;
				if ((uint)index < (uint)cells.Length)
				{
					cells[index].Version = 0;
				}
			}
		}
	}

	/// <summary>
	/// Per-floor array of environment states. Only cells visited by steady environment effects
	/// are filled, and a visited cell is refreshed only after its state was invalidated.
	/// 층별 환경 상태 배열입니다. 환경 효과가 방문한 셀만 채우고, 무효화된 셀만 다시 갱신합니다.
	/// </summary>
	internal sealed class EnvironmentCellGrid
	{
		private static readonly AccessTools.FieldRef<RegionAndRoomUpdater, bool> UpdaterInitialized =
			AccessTools.FieldRefAccess<RegionAndRoomUpdater, bool>("initialized");

		private static readonly AccessTools.FieldRef<RegionAndRoomUpdater, bool> UpdaterWorking =
			AccessTools.FieldRefAccess<RegionAndRoomUpdater, bool>("working");

		internal readonly Map Map;
		internal readonly TemperatureGrid Temperature;
		internal readonly EnvironmentCellState[] Cells;
		internal readonly int SizeX;
		internal readonly int SizeZ;

		internal RegionGrid Regions;
		internal RoofGrid Roof;
		internal TerrainGrid Terrain;

		private readonly EnvironmentRevision _revision;

		internal EnvironmentCellGrid(TemperatureGrid temperature, EnvironmentRevision revision)
		{
			Temperature = temperature;
			Map = temperature.Map;
			_revision = revision;
			SizeX = Map.Size.x;
			SizeZ = Map.Size.z;
			Cells = new EnvironmentCellState[temperature.CellCount];
			Regions = Map.regionGrid;
			Roof = Map.roofGrid;
			Terrain = Map.terrainGrid;
			revision.Grids.Add(this);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal bool Contains(IntVec3 cell) =>
			(uint)cell.x < (uint)SizeX && (uint)cell.z < (uint)SizeZ;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal bool IsValid(int index) => Cells[index].Version == _revision.Topology;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal Room Prepare(IntVec3 cell, int index, bool perFloor)
		{
			var map = Map;
			if (perFloor)
			{
				return PrepareSlow(cell, index, true);
			}

			if (!ReferenceEquals(Regions, map.regionGrid)
			    || !ReferenceEquals(Roof, map.roofGrid)
			    || !ReferenceEquals(Terrain, map.terrainGrid)
			    || map.regionDirtyer.AnyDirty
			    || !UpdaterInitialized(map.regionAndRoomUpdater)
			    || UpdaterWorking(map.regionAndRoomUpdater))
			{
				return PrepareSlow(cell, index, false);
			}

			ref var state = ref Cells[index];
			if (state.Version == _revision.Topology)
			{
				return state.Room;
			}

			return PrepareSlow(cell, index, false);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private Room PrepareSlow(IntVec3 cell, int index, bool perFloor)
		{
			var map = Map;
			if (!ReferenceEquals(Regions, map.regionGrid)
			    || !ReferenceEquals(Roof, map.roofGrid)
			    || !ReferenceEquals(Terrain, map.terrainGrid))
			{
				Regions = map.regionGrid;
				Roof = map.roofGrid;
				Terrain = map.terrainGrid;
				_revision.InvalidateTopology();
			}

			var updater = map.regionAndRoomUpdater;
			if (NeedsRefresh(updater, perFloor))
			{
				// Preserve vanilla rebuilding and its behavior while rebuilding is disabled.
				// 바닐라의 구역 재생성과, 재생성이 꺼져 있을 때의 동작을 유지합니다.
				var room = cell.GetRoom(map);
				Cells[index].Version = 0;
				if (NeedsRefresh(updater, perFloor))
				{
					return room;
				}

				Fill(cell, index, room);
				return room;
			}

			if (IsValid(index))
			{
				return Cells[index].Room;
			}

			var currentRoom = cell.GetRoom(map);
			Fill(cell, index, currentRoom);
			return currentRoom;
		}

		private bool NeedsRefresh(RegionAndRoomUpdater updater, bool perFloor) =>
			Map.regionDirtyer.AnyDirty || !UpdaterInitialized(updater) || UpdaterWorking(updater)
			|| (perFloor && LogicalFloorsBridge.EnvironmentRegionsNeedRefresh(Map, Temperature.Floor));

		private void Fill(IntVec3 cell, int index, Room room)
		{
			var flags = EnvironmentCellFlags.Valid;
			if (Map.roofGrid.Roofed(cell))
			{
				flags |= EnvironmentCellFlags.Roofed;
			}

			if (room != null && room.UsesOutdoorTemperature)
			{
				flags |= EnvironmentCellFlags.OutdoorRoom;
			}

			var terrain = cell.GetTerrain(Map);
			ref var state = ref Cells[index];
			state.Room = room;
			state.Terrain = terrain;
			state.Flags = flags;
			state.Version = _revision.Topology;
		}
	}
}
