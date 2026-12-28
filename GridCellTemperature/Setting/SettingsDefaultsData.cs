namespace GridCellTemperature
{
	/// <summary>
	/// Default mod settings loaded from Settings/SettingsDefaults.xml.
	/// AppData overrides these; missing AppData keys fall back to these values.
	/// </summary>
	public class SettingsDefaultsData
	{
		public bool viewSimTickTime = false;
		public int simulationPeriodTicks = 60;
		public int baseHeatTransferCoefficient = 3;
		public float airDiffusivity = 1f;
		public float wallDiffusivity = 0.2f;
		public float wallMassDiffusivity = 0.05f;
		public float skyDiffusivity = 0.3f;
		public float roofDiffusivity = 0.025f;
		public float thickRoofDiffusivity = 0.002f;
		public float roomDiffusivity = 0.5f;
		public float ventOutdoorMaxDeltaPerTick = 6f;
		public float outdoorHeatCapacityPerCell = 5f;
		public float outdoorHeatAbsorptionRate = 0.05f;
		public float outdoorTemperatureRecoveryRate = 0.01f;
		public float vacuumIndoorExchangeMultiplier = 0.1f;
		public float vacuumOutdoorDiffusionMultiplier = 4f;
		public float doorExchangeCoeff = 0.25f;
		public float ventExchangeCoeff = 1f;
		public float vacuumPassableExchangeCoeff = 0.5f;
		public float impassableBuildingExchangeCoeff = 1f;
		public float passableBuildingExchangeCoeff = 0.35f;
		public int thermostatVentStyle = 0;
		public bool vanillaVentThermostat = false;
		public float vanillaVentTargetTemperature = 21f;
		public bool logicalFloorsStairHeatExchange = true;
		public bool devShowOutdoorReservoir = true;
		public bool devShowOutdoorCell = true;
		public bool devShowCellInfo = true;
		public bool devShowRegions = false;
		public bool devShowFloorInfo = false;
	}
}
