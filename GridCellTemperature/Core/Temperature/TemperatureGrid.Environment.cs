using System.Runtime.CompilerServices;
using Verse;

namespace GridCellTemperature.Core
{
	public partial class TemperatureGrid
	{
		private EnvironmentRevision _environmentRevision;
		private EnvironmentCellGrid _environment;
		private MapEvents _environmentEvents;

		internal int CellCount => _temperatures1.Length;
		internal int Floor => _floor;

		internal float[] PublishedTemperatures
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _publishedTemperatures;
		}

		internal EnvironmentCellGrid Environment
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _environment ?? CreateEnvironment();
		}

		private EnvironmentCellGrid CreateEnvironment()
		{
			var primary = _floor == 0 ? this : PrimaryGrid(_map) ?? this;
			var revision = primary.GetEnvironmentRevision();
			_environment = new EnvironmentCellGrid(this, revision);
			return _environment;
		}

		private EnvironmentRevision GetEnvironmentRevision()
		{
			if (_environmentRevision != null)
			{
				return _environmentRevision;
			}

			_environmentRevision = new EnvironmentRevision();
			_environmentEvents = _map.events;
			if (_environmentEvents != null)
			{
				_environmentEvents.TerrainChanged += OnEnvironmentTerrainChanged;
				_environmentEvents.RoofChanged += OnEnvironmentRoofChanged;
				_environmentEvents.RegionsRoomsChanged += OnEnvironmentRegionsChanged;
			}

			return _environmentRevision;
		}

		private void OnEnvironmentTerrainChanged(IntVec3 cell)
		{
			_environmentRevision?.InvalidateCell(cell.z * _mapSizeX + cell.x);
		}

		private void OnEnvironmentRoofChanged(IntVec3 cell)
		{
			_environmentRevision?.InvalidateTopology();
		}

		private void OnEnvironmentRegionsChanged()
		{
			_environmentRevision?.InvalidateTopology();
		}

		internal static void InvalidateEnvironment(Map map)
		{
			if (map != null && temperatureGrids.TryGetValue(map.uniqueID, out var primary))
			{
				primary._environmentRevision?.InvalidateTopology();
			}
		}

		internal static void InvalidateEnvironmentCell(Map map, IntVec3 cell)
		{
			if (map != null && temperatureGrids.TryGetValue(map.uniqueID, out var primary))
			{
				primary.OnEnvironmentTerrainChanged(cell);
			}
		}

		internal static void InvalidateAllEnvironments()
		{
			foreach (var primary in temperatureGrids.Values)
			{
				primary._environmentRevision?.InvalidateTopology();
			}
		}

		internal static void InvalidateDiffusion(Map map)
		{
			if (map == null || !temperatureGrids.TryGetValue(map.uniqueID, out var primary))
			{
				return;
			}

			primary.MarkDiffusionDirty();
			if (floorTemperatureGrids.IsEmpty)
			{
				return;
			}

			foreach (var pair in floorTemperatureGrids)
			{
				if ((int)(pair.Key >> 32) == map.uniqueID)
				{
					pair.Value.MarkDiffusionDirty();
				}
			}
		}

		private void ReleaseEnvironment()
		{
			if (_environmentEvents != null)
			{
				_environmentEvents.TerrainChanged -= OnEnvironmentTerrainChanged;
				_environmentEvents.RoofChanged -= OnEnvironmentRoofChanged;
				_environmentEvents.RegionsRoomsChanged -= OnEnvironmentRegionsChanged;
				_environmentEvents = null;
			}

			_environment = null;
			_environmentRevision = null;
		}
	}
}
