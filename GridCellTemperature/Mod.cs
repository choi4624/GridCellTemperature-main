using GridCellTemperature.Core;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GridCellTemperature
{
	public sealed class Mod : Verse.Mod
	{
		public const bool CheckTickTime = true;

		public const string Id = "GridCellTemperature";
		public const string Name = "GridCell Temperature";
		public const string Version = "1.0";
		public static Mod Instance;

		private static Vector2 _settingsScrollPosition;

		public Mod(ModContentPack content)
		  : base(content)
		{
			Mod.Instance = this;
			Settings.LoadDefaultsFromXml(content);
			GetSettings<Settings>();
			var harmony = new Harmony("GridCellTemperature");
			harmony.PatchAll();
			GridCellTemperature.Core.StairHeatExchanger.Install(harmony);

			Mod.Log("Initialized");
		}

		public static void Log(string message) => Verse.Log.Message(Mod.PrefixMessage(message));

		public static void Warning(string message) => Verse.Log.Warning(Mod.PrefixMessage(message));

		public static void Error(string message) => Verse.Log.Error(Mod.PrefixMessage(message));

		private static string PrefixMessage(string message) => $"[GridCellTemperature v{Version}] " + message;

		public override void DoSettingsWindowContents(Rect inRect)
		{
			var listingSettings = new Listing_Settings();
			var viewRect = new Rect(0f, 0f, inRect.width - 24f, 99999f);
			listingSettings.BeginScrollView(inRect, ref _settingsScrollPosition, ref viewRect);

			if (listingSettings.ButtonText("GridCellTemperature.SettingsReset".Translate(), null, 1f))
			{
				Settings.Reset();
			}

			listingSettings.Gap(6f);

			listingSettings.CheckboxLabeled(
				"GridCellTemperature.SettingsViewSimTickTime".Translate(),
				ref Settings.viewSimTickTime.Value);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsSimulationPeriod".Translate(),
				ref Settings.simulationPeriodTicks.Value, 60, 180, 60);

			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsBaseHeatTransfer".Translate(),
				ref Settings.baseHeatTransferCoefficient.Value, 1, 4, 1);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsAirDiffusivity".Translate(),
				ref Settings.airDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsWallDiffusivity".Translate(),
				ref Settings.wallDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsWallMassDiffusivity".Translate(),
				ref Settings.wallMassDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsSkyDiffusivity".Translate(),
				ref Settings.skyDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsRoofDiffusivity".Translate(),
				ref Settings.roofDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsThickRoofDiffusivity".Translate(),
				ref Settings.thickRoofDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsRoomDiffusivity".Translate(),
				ref Settings.roomDiffusivity.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsVentOutdoorMaxDeltaPerTick".Translate(),
				ref Settings.ventOutdoorMaxDeltaPerTick.Value, 0f, 20f, 0.1f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsOutdoorHeatCapacityPerCell".Translate(),
				ref Settings.outdoorHeatCapacityPerCell.Value, 0.1f, 100f, 0.1f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsOutdoorHeatAbsorptionRate".Translate(),
				ref Settings.outdoorHeatAbsorptionRate.Value, 0f, 1f, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsOutdoorTemperatureRecoveryRate".Translate(),
				ref Settings.outdoorTemperatureRecoveryRate.Value, 0f, 0.1f, 0.001f);

			listingSettings.Gap(6f);
			listingSettings.Label("GridCellTemperature.SettingsVacuumHeader".Translate());
			listingSettings.Label("GridCellTemperature.SettingsVacuumDescription".Translate());
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsVacuumIndoorExchangeMultiplier".Translate(),
				ref Settings.vacuumIndoorExchangeMultiplier.Value, 0f, 1f, 0.01f,
				(Settings.vacuumIndoorExchangeMultiplier.Value * 100f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%");
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsVacuumOutdoorDiffusionMultiplier".Translate(),
				ref Settings.vacuumOutdoorDiffusionMultiplier.Value, 1f, 20f, 0.1f,
				Settings.vacuumOutdoorDiffusionMultiplier.Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "x");

			listingSettings.Gap(6f);
			listingSettings.Label("GridCellTemperature.SettingsBuildingDefaultsHeader".Translate());
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsDoorExchangeCoeff".Translate(),
				ref Settings.doorExchangeCoeff.Value, 0f, Settings.MaxDoorExchangeCoeff, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsVentExchangeCoeff".Translate(),
				ref Settings.ventExchangeCoeff.Value, 0f, Settings.MaxVentExchangeCoeff, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsVacuumPassableExchangeCoeff".Translate(),
				ref Settings.vacuumPassableExchangeCoeff.Value, 0f, Settings.MaxBuildingExchangeCoeff, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsImpassableBuildingExchangeCoeff".Translate(),
				ref Settings.impassableBuildingExchangeCoeff.Value, 0f, Settings.MaxBuildingExchangeCoeff, 0.001f);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsPassableBuildingExchangeCoeff".Translate(),
				ref Settings.passableBuildingExchangeCoeff.Value, 0f, Settings.MaxBuildingExchangeCoeff, 0.001f);

			listingSettings.Gap(6f);
			listingSettings.Label("GridCellTemperature.SettingsThermostatHeader".Translate());
			var styleCount = System.Enum.GetValues(typeof(ThermalBuildingUtil.ThermostatStyle)).Length;
			var styleIndex = Settings.thermostatVentStyle.Value;
			if (styleIndex < 0 || styleIndex >= styleCount)
			{
				styleIndex = 0;
			}
			if (listingSettings.ButtonText(
				"GridCellTemperature.SettingsThermostatStyle".Translate() + ": "
				+ ("GridCellTemperature.ThermostatStyleName" + styleIndex).Translate(), null, 1f))
			{
				Settings.thermostatVentStyle.Value = (styleIndex + 1) % styleCount;
			}
			listingSettings.Label(("GridCellTemperature.ThermostatStyleDesc" + styleIndex).Translate());
			listingSettings.CheckboxLabeled(
				"GridCellTemperature.SettingsVanillaVentThermostat".Translate(),
				ref Settings.vanillaVentThermostat.Value);
			listingSettings.SliderLabeled(
				"GridCellTemperature.SettingsVanillaVentTargetTemperature".Translate(),
				ref Settings.vanillaVentTargetTemperature.Value, -50f, 60f, 1f);

			var logicalFloors = LogicalFloorsBridge.IsModActive;
			if (logicalFloors)
			{
				listingSettings.Gap(6f);
				listingSettings.Label("GridCellTemperature.SettingsLogicalFloorsHeader".Translate());
				listingSettings.CheckboxLabeled(
					"GridCellTemperature.SettingsLogicalFloorsStairHeatExchange".Translate(),
					ref Settings.logicalFloorsStairHeatExchange.Value);
			}

			listingSettings.Gap(6f);
			listingSettings.Label("GridCellTemperature.SettingsDevReadoutHeader".Translate());
			listingSettings.CheckboxLabeled(
				"GridCellTemperature.SettingsDevShowOutdoorReservoir".Translate(),
				ref Settings.devShowOutdoorReservoir.Value);
			listingSettings.CheckboxLabeled(
				"GridCellTemperature.SettingsDevShowOutdoorCell".Translate(),
				ref Settings.devShowOutdoorCell.Value);
			listingSettings.CheckboxLabeled(
				"GridCellTemperature.SettingsDevShowCellInfo".Translate(),
				ref Settings.devShowCellInfo.Value);
			listingSettings.CheckboxLabeled(
				"GridCellTemperature.SettingsDevShowRegions".Translate(),
				ref Settings.devShowRegions.Value);
			if (logicalFloors)
			{
				listingSettings.CheckboxLabeled(
					"GridCellTemperature.SettingsDevShowFloorInfo".Translate(),
					ref Settings.devShowFloorInfo.Value);
			}

			listingSettings.EndScrollView(ref viewRect);
		}

		public override string SettingsCategory() => "GridCellTemperature.SettingsCategory".Translate();

		public override void WriteSettings()
		{
			base.WriteSettings();

			if (Current.ProgramState != ProgramState.Playing)
			{
				return;
			}

			foreach (var map in Find.Maps)
			{
				ThermalBuildingUtil.RefreshAllBuildings(map);
			}
		}
	}
}
