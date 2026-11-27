using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Per-cell heat diffusion math: computes a cell's next temperature from its 4 neighbors,
	// walls, roofing, and ventilation overrides. Pure/stateless aside from reading the grid arrays,
	// so it is safe to call from worker threads inside Parallel.For (see TemperatureGrid.Simulation.cs).
	// [KR] 셀 단위 열 확산 계산을 담당합니다: 4방향 이웃, 벽, 지붕, 환기 오버라이드를 바탕으로
	// 셀의 다음 온도를 계산합니다. 그리드 배열을 읽는 것 외에는 순수/무상태이므로
	// Parallel.For 내부의 워커 스레드에서 호출해도 안전합니다 (TemperatureGrid.Simulation.cs 참고).
	public partial class TemperatureGrid
	{
		/// <summary>
		/// Calibrated so conductance 1.0 (air-like) matches the old 4-neighbor 0.2 step.
		/// Values above 1 converge faster without oscillation.
		/// </summary>
		private const float ExchangeSharpness = 1.609437912f;

		/// <summary>
		/// [EN] Computes the next temperature of cell (x, y) by blending its current energy with
		/// the weighted contribution of its 4 neighbors (walls, air, or vents), then applying
		/// roof/sky diffusivity and clamping to the simulation's valid temperature range.
		/// [KR] 셀 (x, y)의 현재 에너지와 4방향 이웃(벽, 공기, 또는 환풍구)의 가중 기여도를
		/// 혼합하여 다음 온도를 계산한 뒤, 지붕/하늘 확산도를 적용하고 시뮬레이션의 유효 온도
		/// 범위로 클램프합니다.
		/// </summary>
		private unsafe float NextCellTemperature(int x, int y,
			float[] tempGrid, IntVec3 size, RoofGrid roofGrid, float outdoorTemperature)
		{
			var index = CellToIndex(x, y, size);

			var cellTemperature = tempGrid[index.Value];

			var ventilation = _ventilationGrids[index.Value];

			bool cellIsWall;
			if (ventilation.HasValue)
			{
				cellIsWall = false;
			}
			else
			{
				cellIsWall = !_airCellGrid[index.Value];
			}

			float roofWeight;
			// Outdoor air returns to the global outdoor reservoir via AbsorbOutdoorCellHeat.
			// Applying sky diffusivity here would discard local heat dumps before they can be absorbed.
			// _hasFloorSnapshot is set only for a Logical Floors tick. Otherwise RoofAt is read live,
			// which is the original single-floor path.
			// _hasFloorSnapshot은 Logical Floors 틱에서만 켜집니다. 그 외에는 기존처럼 RoofAt을 바로 읽습니다.
			if (_outdoorCellGrid[index.Value])
			{
				roofWeight = 0f;
			}
			else
			{
				var openSky = false;
				var thickRoof = false;
				if (_hasFloorSnapshot)
				{
					var kind = _roofKinds[index.Value];
					openSky = kind == 0;
					thickRoof = kind == 2;
				}
				else
				{
					var roofDef = roofGrid.RoofAt(index.Value);
					openSky = roofDef == null;
					thickRoof = roofDef != null && roofDef.isThickRoof;
				}

				if (openSky)
				{
					roofWeight = Settings.skyDiffusivity.Value;
				}
				else
				{
					roofWeight = thickRoof ? Settings.thickRoofDiffusivity.Value : Settings.roofDiffusivity.Value;
				}
			}

			if (cellIsWall)
			{
				roofWeight = Mathf.Min(roofWeight, Settings.roofDiffusivity.Value);
			}

			var temperatures = stackalloc float[4];
			var weights = stackalloc float[4];
			(temperatures[0], weights[0]) = GetCellInfo(x + 1, y, size, cellIsWall, tempGrid, outdoorTemperature);
			(temperatures[1], weights[1]) = GetCellInfo(x, y + 1, size, cellIsWall, tempGrid, outdoorTemperature);
			(temperatures[2], weights[2]) = GetCellInfo(x - 1, y, size, cellIsWall, tempGrid, outdoorTemperature);
			(temperatures[3], weights[3]) = GetCellInfo(x, y - 1, size, cellIsWall, tempGrid, outdoorTemperature);

			var baseHeatTransferCoefficient = Settings.baseHeatTransferCoefficient.Value;

			var cellEnergy = cellTemperature - outdoorTemperature;
			var cellEnergySign = Mathf.Sign(cellEnergy);
			var cellEnergyValue = Mathf.Abs(cellEnergy);
			for (var c = 1; c < baseHeatTransferCoefficient; c++)
			{
				cellEnergyValue *= cellEnergyValue;
			}
			cellEnergyValue *= cellEnergySign;

			var weightedTarget = 0f;
			var totalWeight = 0f;
			for (var i = 0; i < 4; i++)
			{
				var weight = weights[i];
				var effectiveWeight = weight;

				var targetCellEnergy = temperatures[i] - outdoorTemperature;
				var targetCellEnergySign = Mathf.Sign(targetCellEnergy);
				var targetCellEnergyValue = Mathf.Abs(targetCellEnergy);
				for (var c = 1; c < baseHeatTransferCoefficient; c++)
				{
					targetCellEnergyValue *= targetCellEnergyValue;
					effectiveWeight *= weights[i];
				}
				targetCellEnergyValue *= targetCellEnergySign;

				weightedTarget += targetCellEnergyValue * effectiveWeight;
				totalWeight += effectiveWeight;
			}

			float newValue;
			if (totalWeight > 0f)
			{
				var conductance = totalWeight / 4f;
				var blend = 1f - Mathf.Exp(-ExchangeSharpness * conductance);
				newValue = Mathf.Lerp(cellEnergyValue, weightedTarget / totalWeight, blend);
			}
			else
			{
				newValue = cellEnergyValue;
			}

			var resultSign = Mathf.Sign(newValue);
			newValue = Mathf.Abs(newValue);
			for (var c = 1; c < baseHeatTransferCoefficient; c++)
			{
				newValue = Mathf.Sqrt(newValue);
			}

			newValue *= 1f - roofWeight;

			var result = newValue * Mathf.Sign(resultSign) + outdoorTemperature;

			if (result > MaxTemperature)
			{
				result = MaxTemperature;
			}
			else if (result < MinTemperature)
			{
				result = MinTemperature;
			}

			return result;
		}

		private (float temperature, float weight) GetCellInfo(int x, int y, IntVec3 size,
			bool baseCellIsWall,
			float[] tempGrid,
			float defaultTemperature)
		{
			var index = CellToIndex(x, y, size);
			float temperature;
			bool isWall;
			if (!index.HasValue)
			{
				temperature = defaultTemperature;
				isWall = false;
			}
			else
			{
				temperature = tempGrid[index.Value];
				var ventilation = _ventilationGrids[index.Value];
				// 공기 통로가 있는 곳은(벤트, 열린문) 따로 처리
				if (ventilation.HasValue)
				{
					isWall = false;
					if (!baseCellIsWall)
					{
						return (temperature, ventilation.Value);
					}
				}
				else
				{
					isWall = !_airCellGrid[index.Value];
				}
			}

			if (baseCellIsWall == isWall)
			{
				if (baseCellIsWall)
				{
					var wallCoeff = Settings.wallMassDiffusivity.Value;
					if (index.HasValue)
					{
						var wallOverride = _wallThermalCoeffs[index.Value];
						if (wallOverride.HasValue)
						{
							wallCoeff = wallOverride.Value;
						}
					}

					return (temperature, wallCoeff);
				}
				else
				{
					return (temperature, Settings.airDiffusivity.Value);
				}
			}
			else
			{
				var crossCoeff = Settings.wallDiffusivity.Value;
				if (index.HasValue)
				{
					var wallOverride = _wallThermalCoeffs[index.Value];
					if (wallOverride.HasValue)
					{
						crossCoeff = wallOverride.Value;
					}
					else
					{
						var ventilation = _ventilationGrids[index.Value];
						if (ventilation.HasValue)
						{
							crossCoeff = ventilation.Value;
						}
					}
				}

				return (temperature, crossCoeff);
			}
		}

		private int? CellToIndex(int x, int y, IntVec3 size)
		{
			if (x < 0 || y < 0 || x >= size.x || y >= size.z)
			{
				return null;
			}

			return CellIndicesUtility.CellToIndex(x, y, size.x);
		}
	}
}
