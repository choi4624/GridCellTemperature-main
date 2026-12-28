using Verse;

namespace GridCellTemperature.Core
{
	// Active thermal set: room air + outdoor + neighbouring wall shell. Async diffusion iterates
	// only these indices so sparse Logical Floors upper decks skip map-wide void cells.
	// 활성 열 집합: 방 공기·실외 + 인접 벽 껍질. 비동기 확산은 이 인덱스만 돌아
	// Logical Floors 위층의 맵 전체 보이드를 건너뜁니다.
	public partial class TemperatureGrid
	{
		private void RebuildActiveCells()
		{
			var len = _airCellGrid.Length;
			var sizeX = _map.Size.x;
			var sizeZ = _map.Size.z;
			if (_activeCellIndices == null || _activeCellIndices.Length != len)
			{
				_activeCellIndices = new int[len];
			}

			if (_activeCellMark == null || _activeCellMark.Length != len)
			{
				_activeCellMark = new bool[len];
			}
			else
			{
				System.Array.Clear(_activeCellMark, 0, len);
			}

			var scratch = _activeCellIndices;
			var marked = _activeCellMark;
			var count = 0;

			void Add(int index)
			{
				if ((uint)index >= (uint)len || marked[index])
				{
					return;
				}

				marked[index] = true;
				scratch[count++] = index;
			}

			for (var i = 0; i < len; i++)
			{
				if (!_airCellGrid[i] && !_outdoorCellGrid[i])
				{
					continue;
				}

				Add(i);

				var x = i % sizeX;
				var z = i / sizeX;
				if (x + 1 < sizeX)
				{
					Add(i + 1);
				}

				if (x > 0)
				{
					Add(i - 1);
				}

				if (z + 1 < sizeZ)
				{
					Add(i + sizeX);
				}

				if (z > 0)
				{
					Add(i - sizeX);
				}
			}

			// Thermal overrides outside the shell (rare) must still diffuse.
			// 껍질 밖 열 오버라이드(드묾)도 확산에 넣습니다.
			for (var i = 0; i < len; i++)
			{
				if (marked[i])
				{
					continue;
				}

				if (_ventilationGrids[i].HasValue || _wallThermalCoeffs[i].HasValue)
				{
					Add(i);
				}
			}

			if (_activeCellCount != count)
			{
				MarkDiffusionDirty();
			}

			_activeCellCount = count;
			RecordDiffusionTopology();
		}
	}
}
