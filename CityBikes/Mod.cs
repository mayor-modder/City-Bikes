using Colossal.Logging;
using Game;
using Game.Modding;
using Game.Prefabs;
using Game.SceneFlow;


namespace Bikeshareprototype;

public class Mod : IMod
{
    public static CityBikesSettings? Settings;
    public static ILog Log = LogManager.GetLogger("CityBikes").SetShowsErrorsInUI(false);



    public void OnLoad(UpdateSystem updateSystem)
    {
        CityBikesDiagnostics.Initialize(System.IO.Path.Combine(UnityEngine.Application.persistentDataPath,
            "ModsSettings", "BikesharePrototype", "support-diagnostics.txt"), message=>Log.Warn(message));
        Log.Info("City Bikes shared mobility service loaded.");
        if(GameManager.instance.modManager.TryGetExecutableAsset(this,out var executable))
            CityBikesMenuArtwork.Configure(executable.path,executable.isLocal);
        CityBikesMenuArtwork.TryRegister();
        Settings = new CityBikesSettings(this); Settings.RegisterInOptionsUI();
        GameManager.instance.localizationManager.onSupportedLocalesChanged += Settings.AddLocale;
        Settings.AddLocale();
        updateSystem.UpdateBefore<StationGarageAccessSystem, Game.Pathfind.PathfindQueueSystem>(SystemUpdatePhase.MainLoop);
        updateSystem.UpdateBefore<ReserveDockParkingSystem, Game.Vehicles.FixParkingLocationSystem>(SystemUpdatePhase.Modification5);
        updateSystem.UpdateAfter<RestoreDockParkingSystem, Game.Vehicles.FixParkingLocationSystem>(SystemUpdatePhase.Modification5);
        updateSystem.UpdateBefore<RackReturnPathSystem, Game.Simulation.PathfindSetupSystem>(SystemUpdatePhase.MainLoop);
        updateSystem.UpdateBefore<SharedRentalSection, Game.UI.InGame.SelectedInfoUISystem>(SystemUpdatePhase.UIUpdate);
        updateSystem.UpdateBefore<BikeInventorySection, Game.UI.InGame.SelectedInfoUISystem>(SystemUpdatePhase.UIUpdate);
        updateSystem.UpdateAt<CityBikesPanelUISystem>(SystemUpdatePhase.UIUpdate);
        updateSystem.UpdateBefore<BikeshareStationPrefabSystem, PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
        updateSystem.UpdateAfter<SidewalkBoundsSystem, Game.Prefabs.ObjectInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
        updateSystem.UpdateAfter<SidewalkLaneSystem, Game.Net.LaneReferencesSystem>(SystemUpdatePhase.Modification4B);
        updateSystem.UpdateAfter<SidewalkPlacementSystem, Game.Objects.NetObjectInitializeSystem>(SystemUpdatePhase.Modification5);
        updateSystem.UpdateAfter<SidewalkLightingSystem, Game.Simulation.StreetLightSystem>(SystemUpdatePhase.GameSimulation);
        updateSystem.UpdateBefore<SidewalkLightPositions, Game.Effects.LightCullingSystem>(SystemUpdatePhase.Rendering);
        updateSystem.UpdateAfter<RestoreStreetLights, Game.Effects.LightCullingSystem>(SystemUpdatePhase.Rendering);
        updateSystem.UpdateBefore<HeavyCollectorPrefabSystem, PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
        updateSystem.UpdateBefore<VanProbePrefabSystem, PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
        updateSystem.UpdateBefore<InterruptedRentalSystem, Game.Simulation.PersonalCarAISystem>(SystemUpdatePhase.GameSimulation);
        updateSystem.UpdateBefore<DepartingBorrowerSystem, Game.Citizens.HouseholdAndCitizenRemoveSystem>(SystemUpdatePhase.Modification2);
        updateSystem.UpdateBefore<BikeshareProbeSystem, Game.Simulation.ResidentAISystem>(SystemUpdatePhase.GameSimulation);
        updateSystem.UpdateBefore<DistributionVanSystem, Game.Simulation.CarNavigationSystem>(SystemUpdatePhase.GameSimulation);
        if(CityBikesDiagnostics.DevelopmentBuild) updateSystem.UpdateBefore<VanProbeSystem, Game.Simulation.CarNavigationSystem>(SystemUpdatePhase.GameSimulation);
        updateSystem.UpdateAfter<CityBikesPaintSystem, Game.Rendering.MeshColorSystem>(SystemUpdatePhase.PreCulling);
        updateSystem.UpdateAfter<CityBikesBrandingSystem, Game.Rendering.ObjectInterpolateSystem>(SystemUpdatePhase.Rendering);

    }

    public void OnDispose()
    {
        CityBikesMenuArtwork.Dispose();
        if (Settings != null)
        {
            GameManager.instance.localizationManager.onSupportedLocalesChanged -= Settings.AddLocale;
            Settings.UnregisterInOptionsUI();
            Settings = null;
        }
        Log.Info(nameof(OnDispose));
    }
}
