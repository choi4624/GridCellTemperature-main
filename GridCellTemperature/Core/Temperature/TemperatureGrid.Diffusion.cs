using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Per-cell heat diffusion. Exchange weights depend on walls, ventilation, roofs and
	// settings, so they are stored as cell state and rebuilt only when those inputs change.
	// Each simulation step then reads the stored weights and the neighboring temperatures.
	// [KR] 셀 단위 열 확산입니다. 교환 가중치는 벽, 환기, 지붕, 설정에 따라 정해지므로 셀 상태로
	// 저장하고 해당 입력이 바뀔 때만 다시 계산합니다. 매 시뮬레이션은 저장된 가중치와 이웃 온도를 읽습니다.
	public partial class TemperatureGrid
	{
		/// <summary>
		/// Calibrated so conductance 1.0 (air-like) matches the old 4-neighbor 0.2 step.
		/// Values above 1 converge faster without oscillation.
		/// </summary>
		private const float ExchangeSharpness = 1.609437912f;

		private struct DiffusionCellState
		{
			internal float East;
			internal float North;
			internal float West;
			internal float South;
			internal float TotalWeight;
			internal float Blend;
			internal float RoofRetention;
		}

		private struct DiffusionSettings : IEquatable<DiffusionSettings>
		{
			internal int Coefficient;
			internal float Sky;
			internal float Roof;
			internal float ThickRoof;
			internal float Air;
			internal float Wall;
			internal float WallMass;
			internal bool Vacuum;
			internal float VacuumIndoor;
			internal float VacuumOutdoor;

			internal static DiffusionSettings Capture(bool vacuum) => new DiffusionSettings
			{
				Coefficient = Settings.baseHeatTransferCoefficient.Value,
				Sky = Settings.skyDiffusivity.Value,
				Roof = Settings.roofDiffusivity.Value,
				ThickRoof = Settings.thickRoofDiffusivity.Value,
				Air = Settings.airDiffusivity.Value,
				Wall = Settings.wallDiffusivity.Value,
				WallMass = Settings.wallMassDiffusivity.Value,
				Vacuum = vacuum,
				VacuumIndoor = vacuum ? VacuumSetting(Settings.vacuumIndoorExchangeMultiplier.Value, 0f, 1f, 0.1f) : 1f,
				VacuumOutdoor = vacuum ? VacuumSetting(Settings.vacuumOutdoorDiffusionMultiplier.Value, 1f, 20f, 4f) : 1f
			};

			public bool Equals(DiffusionSettings other) =>
				Coefficient == other.Coefficient
				&& Sky == other.Sky
				&& Roof == other.Roof
				&& ThickRoof == other.ThickRoof
				&& Air == other.Air
				&& Wall == other.Wall
				&& WallMass == other.WallMass
				&& Vacuum == other.Vacuum
				&& VacuumIndoor == other.VacuumIndoor
				&& VacuumOutdoor == other.VacuumOutdoor;

			public override bool Equals(object obj) => obj is DiffusionSettings other && Equals(other);
			public override int GetHashCode() => Coefficient;
		}

		private DiffusionCellState[] _diffusionCells;
		private byte[] _diffusionTopology;
		private DiffusionSettings _diffusionSettings;
		private int _diffusionRevision = 1;
		private int _builtDiffusionRevision;
		private bool _builtDiffusionFullMap;
		private bool _builtDiffusionFloorSnapshot;

		internal void MarkDiffusionDirty()
		{
			Interlocked.Increment(ref _diffusionRevision);
		}

		private void RecordDiffusionTopology()
		{
			var len = _airCellGrid.Length;
			if (_diffusionTopology == null)
			{
				_diffusionTopology = new byte[len];
				MarkDiffusionDirty();
			}

			var changed = false;
			var topology = _diffusionTopology;
			for (var i = 0; i < len; i++)
			{
				var value = (byte)((_airCellGrid[i] ? 1 : 0) | (_outdoorCellGrid[i] ? 2 : 0));
				if (topology[i] != value)
				{
					topology[i] = value;
					changed = true;
				}
			}

			if (changed)
			{
				MarkDiffusionDirty();
			}
		}

		private void PrepareDiffusion(IntVec3 size, RoofGrid roofGrid, bool fullMap)
		{
			var settings = DiffusionSettings.Capture(_isVacuumMap);
			var settingsChanged = !settings.Equals(_diffusionSettings);
			var revision = Volatile.Read(ref _diffusionRevision);
			var len = _temperatures1.Length;

			if (_diffusionCells != null
			    && revision == _builtDiffusionRevision
			    && !settingsChanged
			    && _builtDiffusionFloorSnapshot == _hasFloorSnapshot
			    && (_builtDiffusionFullMap || !fullMap))
			{
				return;
			}

			_diffusionCells ??= new DiffusionCellState[len];
			_diffusionSettings = settings;

			if (fullMap)
			{
				Parallel.For(0, len, i => BuildDiffusionCell(i, size, roofGrid, settings));
			}
			else
			{
				var active = _activeCellIndices;
				Parallel.For(0, _activeCellCount, a => BuildDiffusionCell(active[a], size, roofGrid, settings));
			}

			_builtDiffusionRevision = revision;
			_builtDiffusionFullMap = fullMap;
			_builtDiffusionFloorSnapshot = _hasFloorSnapshot;
		}

		private void BuildDiffusionCell(int index, IntVec3 size, RoofGrid roofGrid, DiffusionSettings settings)
		{
			var x = index % size.x;
			var y = index / size.x;
			var cellIsWall = !_ventilationGrids[index].HasValue && !_airCellGrid[index];

			float roofWeight;
			int kind = 0;
			// Outdoor air returns to the global outdoor reservoir via AbsorbOutdoorCellHeat.
			// Applying sky diffusivity here would discard local heat dumps before they can be absorbed.
			if (_outdoorCellGrid[index])
			{
				roofWeight = 0f;
			}
			else
			{
				if (_hasFloorSnapshot)
				{
					kind = _roofKinds[index];
				}
				else
				{
					var roofDef = roofGrid.RoofAt(index);
					kind = roofDef == null ? 0 : roofDef.isThickRoof ? 2 : 1;
				}

				roofWeight = kind == 0 ? settings.Sky : kind == 2 ? settings.ThickRoof : settings.Roof;
			}

			if (cellIsWall)
			{
				roofWeight = Mathf.Min(roofWeight, settings.Roof);
			}

			// Unroofed indoor air is directly exposed to space and keeps its normal exchange.
			if (settings.Vacuum && !_outdoorCellGrid[index]
			    && (kind != 0 || cellIsWall || VacuumBoundaryAt(index) == VacuumBoundarySealed))
			{
				roofWeight *= settings.VacuumIndoor;
			}

			var state = new DiffusionCellState();
			state.East = DiffusionWeight(index, x + 1, y, size, cellIsWall, settings);
			state.North = DiffusionWeight(index, x, y + 1, size, cellIsWall, settings);
			state.West = DiffusionWeight(index, x - 1, y, size, cellIsWall, settings);
			state.South = DiffusionWeight(index, x, y - 1, size, cellIsWall, settings);

			var totalWeight = 0f;
			totalWeight += state.East;
			totalWeight += state.North;
			totalWeight += state.West;
			totalWeight += state.South;
			state.TotalWeight = totalWeight;
			if (totalWeight > 0f)
			{
				var conductance = totalWeight / 4f;
				state.Blend = 1f - Mathf.Exp(-ExchangeSharpness * conductance);
			}

			state.RoofRetention = 1f - roofWeight;
			_diffusionCells[index] = state;
		}

		private static float EffectiveWeight(float weight, int coefficient)
		{
			var effectiveWeight = weight;
			for (var c = 1; c < coefficient; c++)
			{
				effectiveWeight *= weight;
			}

			return effectiveWeight;
		}

		private float ExchangeWeight(int x, int y, IntVec3 size, bool baseCellIsWall, DiffusionSettings settings)
		{
			var inside = x >= 0 && y >= 0 && x < size.x && y < size.z;
			var index = inside ? y * size.x + x : 0;
			bool isWall;
			if (!inside)
			{
				isWall = false;
			}
			else
			{
				var ventilation = _ventilationGrids[index];
				// 공기 통로가 있는 곳은(벤트, 열린문) 따로 처리
				if (ventilation.HasValue)
				{
					isWall = false;
					if (!baseCellIsWall)
					{
						return ventilation.Value;
					}
				}
				else
				{
					isWall = !_airCellGrid[index];
				}
			}

			if (baseCellIsWall == isWall)
			{
				if (baseCellIsWall)
				{
					if (inside && _wallThermalCoeffs[index].HasValue)
					{
						return _wallThermalCoeffs[index].Value;
					}

					return settings.WallMass;
				}

				return settings.Air;
			}

			if (inside)
			{
				var wallOverride = _wallThermalCoeffs[index];
				if (wallOverride.HasValue)
				{
					return wallOverride.Value;
				}

				var ventilation = _ventilationGrids[index];
				if (ventilation.HasValue)
				{
					return ventilation.Value;
				}
			}

			return settings.Wall;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static float TransformEnergy(float temperature, float outdoorTemperature, int coefficient)
		{
			var energy = temperature - outdoorTemperature;
			var sign = Mathf.Sign(energy);
			var value = Mathf.Abs(energy);
			for (var c = 1; c < coefficient; c++)
			{
				value *= value;
			}

			return value * sign;
		}

		private float NextCellTemperature(int index, float[] tempGrid, IntVec3 size, float outdoorTemperature)
		{
			ref readonly var state = ref _diffusionCells[index];
			var coefficient = _diffusionSettings.Coefficient;
			var x = index % size.x;
			var y = index / size.x;

			var cellEnergy = TransformEnergy(tempGrid[index], outdoorTemperature, coefficient);

			var east = x + 1 < size.x ? tempGrid[index + 1] : outdoorTemperature;
			var north = y + 1 < size.z ? tempGrid[index + size.x] : outdoorTemperature;
			var west = x > 0 ? tempGrid[index - 1] : outdoorTemperature;
			var south = y > 0 ? tempGrid[index - size.x] : outdoorTemperature;

			var weightedTarget = 0f;
			weightedTarget += TransformEnergy(east, outdoorTemperature, coefficient) * state.East;
			weightedTarget += TransformEnergy(north, outdoorTemperature, coefficient) * state.North;
			weightedTarget += TransformEnergy(west, outdoorTemperature, coefficient) * state.West;
			weightedTarget += TransformEnergy(south, outdoorTemperature, coefficient) * state.South;

			float newValue;
			if (state.TotalWeight > 0f)
			{
				newValue = Mathf.Lerp(cellEnergy, weightedTarget / state.TotalWeight, state.Blend);
			}
			else
			{
				newValue = cellEnergy;
			}

			var resultSign = Mathf.Sign(newValue);
			newValue = Mathf.Abs(newValue);
			for (var c = 1; c < coefficient; c++)
			{
				newValue = Mathf.Sqrt(newValue);
			}

			newValue *= state.RoofRetention;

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
