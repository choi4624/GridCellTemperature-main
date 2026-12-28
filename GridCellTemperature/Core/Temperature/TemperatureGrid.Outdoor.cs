using UnityEngine;

namespace GridCellTemperature.Core
{
	// [EN] Outdoor thermal reservoir handling: absorbs excess heat from outdoor cells back toward
	// the base outdoor temperature and drifts the outdoor offset back toward zero over time.
	// Called once per tick from AsyncSimulationTick, off the main thread.
	// [KR] 실외 열 저장소 처리를 담당합니다: 실외 셀의 초과 열을 기본 실외 온도 쪽으로 흡수하고,
	// 실외 오프셋을 시간에 따라 0으로 서서히 복귀시킵니다. AsyncSimulationTick에서 틱마다 한 번,
	// 메인 스레드가 아닌 곳에서 호출됩니다.
	public partial class TemperatureGrid
	{
		/// <param name="externalHeat">
		/// Heat in cell-degrees dumped into (or drawn from) the outdoor reservoir this tick
		/// (e.g. indoor-outdoor vent leaks). Positive warms the outdoor offset.
		/// </param>
		/// <summary>
		/// [EN] Absorbs excess heat from outdoor cells (pulling them toward the base outdoor
		/// temperature) plus any externally supplied heat, folds it into the outdoor offset, and
		/// applies gradual recovery of that offset back toward zero.
		/// [KR] 실외 셀의 초과 열(기본 실외 온도 쪽으로 당김)과 외부에서 전달된 열을 흡수하여
		/// 실외 오프셋에 반영하고, 해당 오프셋을 점진적으로 0쪽으로 복귀시킵니다.
		/// </summary>
		private void AbsorbOutdoorCellHeat(float externalHeat)
		{
			var effectiveOutdoorTemperature = _hasFloorSnapshot ? _capturedOutdoorTemp : EffectiveOutdoorTemperature;
			var temperatures = CurrentTemperatures;
			var vacuumMultiplier = VacuumOutdoorMultiplier;
			var outdoorAbsorptionRate = Mathf.Clamp01(Settings.outdoorHeatAbsorptionRate.Value * vacuumMultiplier);
			var outdoorRecoveryRate = Mathf.Clamp01(Settings.outdoorTemperatureRecoveryRate.Value * vacuumMultiplier);
			float absorbedTemperature = externalHeat;

			if (outdoorAbsorptionRate > 0f && _outdoorCellCount > 0)
			{
				for (var i = 0; i < temperatures.Length; i++)
				{
					if (!_outdoorCellGrid[i])
					{
						continue;
					}

					var excess = temperatures[i] - effectiveOutdoorTemperature;
					if (Mathf.Abs(excess) < 0.0001f)
					{
						continue;
					}

					var captured = excess * outdoorAbsorptionRate;
					temperatures[i] -= captured;
					absorbedTemperature += captured;
				}
			}

			// Every floor pours into the same reservoir (the ground grid's offset). Recovery toward
			// zero runs once per map, on the host, so floors do not each pull it back.
			// 모든 층은 같은 저장소(지상 그리드의 오프셋)에 흘려 넣습니다. 0 쪽으로의 복귀는
			// 맵당 한 번만, 호스트에서 실행해 층마다 복귀가 겹치지 않게 합니다.
			var host = OutdoorHost;
			var outdoorThermalMass = OutdoorThermalMass;
			host._outdoorTemperatureOffset += absorbedTemperature / outdoorThermalMass;

			if (host == this && outdoorRecoveryRate > 0f)
			{
				_outdoorTemperatureOffset += (0f - _outdoorTemperatureOffset) * outdoorRecoveryRate;
			}
		}
	}
}
