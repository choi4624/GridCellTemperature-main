using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Verse;

namespace GridCellTemperature
{
	public class Settings : ModSettings
	{
		/// <summary>
		/// Written on save for diagnostics only. Version differences never wipe AppData;
		/// missing keys use XML defaults, and players reset manually via the settings button.
		/// </summary>
		private const int SettingsVersion = 10;

		public const float MaxBuildingExchangeCoeff = 5f;
		public const float MaxDoorExchangeCoeff = 1f;

		/// <summary>
		/// Vent links clamp the effective rate with Clamp01, so values above 1 only
		/// matter until that product saturates. 10 stays inside the stable range.
		/// </summary>
		public const float MaxVentExchangeCoeff = 10f;

		// Constructor fallbacks; overwritten by Settings/SettingsDefaults.xml before AppData load.
		public static readonly Setting<bool> viewSimTickTime = new(nameof(viewSimTickTime), false);
		public static readonly Setting<int> simulationPeriodTicks = new(nameof(simulationPeriodTicks), 60);
		public static readonly Setting<int> baseHeatTransferCoefficient = new(nameof(baseHeatTransferCoefficient), 3);
		public static readonly Setting<float> airDiffusivity = new(nameof(airDiffusivity), 1f);
		public static readonly Setting<float> wallDiffusivity = new(nameof(wallDiffusivity), 0.2f);
		public static readonly Setting<float> wallMassDiffusivity = new(nameof(wallMassDiffusivity), 0.05f);
		public static readonly Setting<float> skyDiffusivity = new(nameof(skyDiffusivity), 0.3f);
		public static readonly Setting<float> roofDiffusivity = new(nameof(roofDiffusivity), 0.025f);
		public static readonly Setting<float> thickRoofDiffusivity = new(nameof(thickRoofDiffusivity), 0.002f);
		public static readonly Setting<float> roomDiffusivity = new(nameof(roomDiffusivity), 0.5f);
		public static readonly Setting<float> ventOutdoorMaxDeltaPerTick = new(nameof(ventOutdoorMaxDeltaPerTick), 6f);
		public static readonly Setting<float> outdoorHeatCapacityPerCell = new(nameof(outdoorHeatCapacityPerCell), 5f);
		public static readonly Setting<float> outdoorHeatAbsorptionRate = new(nameof(outdoorHeatAbsorptionRate), 0.05f);
		public static readonly Setting<float> outdoorTemperatureRecoveryRate = new(nameof(outdoorTemperatureRecoveryRate), 0.01f);
		public static readonly Setting<float> vacuumIndoorExchangeMultiplier = new(nameof(vacuumIndoorExchangeMultiplier), 0.1f);
		public static readonly Setting<float> vacuumOutdoorDiffusionMultiplier = new(nameof(vacuumOutdoorDiffusionMultiplier), 4f);
		public static readonly Setting<float> doorExchangeCoeff = new(nameof(doorExchangeCoeff), 0.25f);
		public static readonly Setting<float> ventExchangeCoeff = new(nameof(ventExchangeCoeff), 1f);
		public static readonly Setting<float> vacuumPassableExchangeCoeff = new(nameof(vacuumPassableExchangeCoeff), 0.5f);
		public static readonly Setting<float> impassableBuildingExchangeCoeff = new(nameof(impassableBuildingExchangeCoeff), 1f);
		public static readonly Setting<float> passableBuildingExchangeCoeff = new(nameof(passableBuildingExchangeCoeff), 0.35f);
		public static readonly Setting<int> thermostatVentStyle = new(nameof(thermostatVentStyle), 0);
		public static readonly Setting<bool> vanillaVentThermostat = new(nameof(vanillaVentThermostat), false);
		public static readonly Setting<float> vanillaVentTargetTemperature = new(nameof(vanillaVentTargetTemperature), 21f);
		public static readonly Setting<bool> logicalFloorsStairHeatExchange = new(nameof(logicalFloorsStairHeatExchange), true);
		public static readonly Setting<bool> devShowOutdoorReservoir = new(nameof(devShowOutdoorReservoir), true);
		public static readonly Setting<bool> devShowOutdoorCell = new(nameof(devShowOutdoorCell), true);
		public static readonly Setting<bool> devShowCellInfo = new(nameof(devShowCellInfo), true);
		public static readonly Setting<bool> devShowRegions = new(nameof(devShowRegions), false);
		public static readonly Setting<bool> devShowFloorInfo = new(nameof(devShowFloorInfo), false);

		private static IEnumerable<Setting> AllSettings
		{
			get
			{
				return (typeof(Settings).GetFields()).Select(member => member.GetValue(null) as Setting).Where(setting => setting != null);
			}
		}

		public static void Reset()
		{
			foreach (Setting setting in AllSettings)
			{
				setting.ToDefault();
			}
		}

		/// <summary>
		/// Loads Settings/SettingsDefaults.xml and applies them as Setting defaults (and current values)
		/// before AppData is scribed on top. Kept outside Defs/ so RimWorld does not treat it as a Def.
		/// </summary>
		public static void LoadDefaultsFromXml(ModContentPack content)
		{
			if (content == null)
			{
				return;
			}

			var path = Path.Combine(content.RootDir, "Settings", "SettingsDefaults.xml");
			if (!File.Exists(path))
			{
				GridCellTemperature.Mod.Warning($"Settings defaults XML not found at {path}; using built-in fallbacks.");
				return;
			}

			try
			{
				var data = DirectXmlLoader.ItemFromXmlFile<SettingsDefaultsData>(path, true);
				if (data == null)
				{
					GridCellTemperature.Mod.Warning($"Failed to parse settings defaults XML at {path}; using built-in fallbacks.");
					return;
				}

				ApplyDefaults(data, resetValues: true);
				GridCellTemperature.Mod.Log($"Loaded settings defaults from {path}");
			}
			catch (Exception e)
			{
				GridCellTemperature.Mod.Error($"Failed to load settings defaults XML: {e}");
			}
		}

		public static void ApplyDefaults(SettingsDefaultsData data, bool resetValues)
		{
			Apply(viewSimTickTime, data.viewSimTickTime, resetValues);
			Apply(simulationPeriodTicks, data.simulationPeriodTicks, resetValues);
			Apply(baseHeatTransferCoefficient, data.baseHeatTransferCoefficient, resetValues);
			Apply(airDiffusivity, data.airDiffusivity, resetValues);
			Apply(wallDiffusivity, data.wallDiffusivity, resetValues);
			Apply(wallMassDiffusivity, data.wallMassDiffusivity, resetValues);
			Apply(skyDiffusivity, data.skyDiffusivity, resetValues);
			Apply(roofDiffusivity, data.roofDiffusivity, resetValues);
			Apply(thickRoofDiffusivity, data.thickRoofDiffusivity, resetValues);
			Apply(roomDiffusivity, data.roomDiffusivity, resetValues);
			Apply(ventOutdoorMaxDeltaPerTick, data.ventOutdoorMaxDeltaPerTick, resetValues);
			Apply(outdoorHeatCapacityPerCell, data.outdoorHeatCapacityPerCell, resetValues);
			Apply(outdoorHeatAbsorptionRate, data.outdoorHeatAbsorptionRate, resetValues);
			Apply(outdoorTemperatureRecoveryRate, data.outdoorTemperatureRecoveryRate, resetValues);
			Apply(vacuumIndoorExchangeMultiplier, data.vacuumIndoorExchangeMultiplier, resetValues);
			Apply(vacuumOutdoorDiffusionMultiplier, data.vacuumOutdoorDiffusionMultiplier, resetValues);
			Apply(doorExchangeCoeff, data.doorExchangeCoeff, resetValues);
			Apply(ventExchangeCoeff, data.ventExchangeCoeff, resetValues);
			Apply(vacuumPassableExchangeCoeff, data.vacuumPassableExchangeCoeff, resetValues);
			Apply(impassableBuildingExchangeCoeff, data.impassableBuildingExchangeCoeff, resetValues);
			Apply(passableBuildingExchangeCoeff, data.passableBuildingExchangeCoeff, resetValues);
			Apply(thermostatVentStyle, data.thermostatVentStyle, resetValues);
			Apply(vanillaVentThermostat, data.vanillaVentThermostat, resetValues);
			Apply(vanillaVentTargetTemperature, data.vanillaVentTargetTemperature, resetValues);
			Apply(logicalFloorsStairHeatExchange, data.logicalFloorsStairHeatExchange, resetValues);
			Apply(devShowOutdoorReservoir, data.devShowOutdoorReservoir, resetValues);
			Apply(devShowOutdoorCell, data.devShowOutdoorCell, resetValues);
			Apply(devShowCellInfo, data.devShowCellInfo, resetValues);
			Apply(devShowRegions, data.devShowRegions, resetValues);
			Apply(devShowFloorInfo, data.devShowFloorInfo, resetValues);
		}

		private static void Apply<T>(Setting<T> setting, T value, bool resetValues) where T : struct
		{
			setting.SetDefault(value);
			if (resetValues)
			{
				setting.ToDefault();
			}
		}

		public override void ExposeData()
		{
			// Always write current schema version on save; on load the value is ignored.
			// Never wipe AppData on version mismatch — keep whatever the player already saved.
			// Missing keys still fall back to XML defaults via Setting.Scribe().
			// Players who want a full reset can use the settings menu button.
			var version = SettingsVersion;
			Scribe_Values.Look(ref version, "SettingsVersion", 0);

			foreach (Setting setting in Settings.AllSettings)
			{
				setting.Scribe();
			}
		}
	}
}
