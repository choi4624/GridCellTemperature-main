using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Map-wide heat exchange rules for vacuum biomes. Sealed boundaries lose less heat to
	// vacuum outdoors, while heat in vacuum outdoor cells spreads and disappears faster.
	// [KR] 진공 바이옴의 맵 단위 열교환 규칙입니다. 밀폐된 경계에서는 진공 실외로 빠져나가는 열을
	// 줄이고, 진공 실외 셀의 열은 더 빠르게 퍼지고 사라지게 합니다.
	public partial class TemperatureGrid
	{
		internal const byte VacuumBoundaryDefault = 0;
		internal const byte VacuumBoundarySealed = 1;
		internal const byte VacuumBoundaryOpen = 2;

		private bool _isVacuumMap;
		private byte[] _vacuumBoundaries;

		private void CaptureVacuumBiome()
		{
			_isVacuumMap = _map.Biome?.inVacuum == true;
		}

		private static float VacuumSetting(float value, float min, float max, float fallback)
		{
			return float.IsFinite(value) ? Mathf.Clamp(value, min, max) : fallback;
		}

		private float VacuumOutdoorMultiplier =>
			_isVacuumMap
				? VacuumSetting(Settings.vacuumOutdoorDiffusionMultiplier.Value, 1f, 20f, 4f)
				: 1f;

		internal void SetVacuumBoundary(IntVec3 cell, byte kind)
		{
			var index = CellIndicesUtility.CellToIndex(cell, _map.Size.x);
			if (_vacuumBoundaries == null)
			{
				if (kind == VacuumBoundaryDefault)
				{
					return;
				}
				_vacuumBoundaries = new byte[_airCellGrid.Length];
			}

			if (_vacuumBoundaries[index] != kind)
			{
				_vacuumBoundaries[index] = kind;
				MarkDiffusionDirty();
			}
		}

		private byte VacuumBoundaryAt(int index) =>
			_vacuumBoundaries != null ? _vacuumBoundaries[index] : VacuumBoundaryDefault;

		private float DiffusionWeight(int index, int x, int y, IntVec3 size, bool cellIsWall, DiffusionSettings settings)
		{
			var weight = EffectiveWeight(ExchangeWeight(x, y, size, cellIsWall, settings), settings.Coefficient);
			if (!settings.Vacuum || weight == 0f)
			{
				return weight;
			}

			var selfOutdoor = _outdoorCellGrid[index];
			var inside = x >= 0 && y >= 0 && x < size.x && y < size.z;
			if (!inside)
			{
				if (selfOutdoor)
				{
					return weight * settings.VacuumOutdoor;
				}

				var boundary = VacuumBoundaryAt(index);
				if (boundary == VacuumBoundaryOpen)
				{
					return weight;
				}
				if (boundary == VacuumBoundarySealed || !_airCellGrid[index])
				{
					return weight * settings.VacuumIndoor;
				}
				return weight;
			}

			var neighbor = y * size.x + x;
			var neighborOutdoor = _outdoorCellGrid[neighbor];
			if (selfOutdoor && neighborOutdoor)
			{
				return weight * settings.VacuumOutdoor;
			}
			if (selfOutdoor == neighborOutdoor)
			{
				return weight;
			}

			var selfBoundary = VacuumBoundaryAt(index);
			var neighborBoundary = VacuumBoundaryAt(neighbor);
			if (selfBoundary == VacuumBoundarySealed || neighborBoundary == VacuumBoundarySealed)
			{
				return weight * settings.VacuumIndoor;
			}
			if (selfBoundary == VacuumBoundaryOpen || neighborBoundary == VacuumBoundaryOpen)
			{
				return weight;
			}

			// Walls and other solid cells separate indoor air from vacuum outdoors.
			if (!_airCellGrid[index] || !_airCellGrid[neighbor])
			{
				return weight * settings.VacuumIndoor;
			}

			// Direct air connections, such as open doors, keep their normal exchange.
			return weight;
		}
	}
}
