using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Game.Modding;
using Game.Settings;
using Game.SceneFlow;


namespace Bikeshareprototype;

[FileLocation("CityBikes")]
public sealed class CityBikesSettings : ModSetting
{
    public static DistributionSettings? Pending;
    public static bool? PendingLending;

    public static bool FundRequested;
    public static string StatusText = "Load a city to see fleet status.";
    public CityBikesSettings(IMod mod) : base(mod) { SetDefaults(); }

    [SettingsUISection("Status")]
    public bool Advanced { get; set; }
    public bool HideAdvanced() => !Advanced;

    [SettingsUISection("Status"), SettingsUIButton, SettingsUIConfirmation,
        SettingsUIDisableByCondition(typeof(CityBikesSettings), nameof(CityUnavailable))]
    public bool ResetToDefaults
    {
        set
        {
            if (!value || CityUnavailable()) return;
            SetDefaults();
            ApplyToCity = true;
        }
    }

    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Status")] public bool DiagnosticLogging
    { get => CityBikesDiagnostics.Enabled; set => CityBikesDiagnostics.Enabled=value; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Status")] public bool TraceRentals
    { get => CityBikesDiagnostics.TraceRentals; set => CityBikesDiagnostics.TraceRentals = value; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service")] public bool Lending { get; set; }

    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service")] public bool Collection { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service"), SettingsUISlider(min=0,max=23,step=1)] public int NightStart { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service"), SettingsUISlider(min=0,max=23,step=1)] public int NightEnd { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service"), SettingsUISlider(min=0,max=90,step=5)] public int Shortage { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service"), SettingsUISlider(min=10,max=100,step=5)] public int DayTarget { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Service"), SettingsUISlider(min=10,max=100,step=5)] public int NightTarget { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=1,max=64,step=1)] public int MaxVans { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=1,max=8,step=1)] public int PerStation { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=1,max=32,step=1)] public int Stops { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=0,max=60,step=1)] public int PartialWait { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=100,max=5000,step=50)] public int Locality { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=500,max=20000,step=100)] public int TripBudget { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Vans"), SettingsUISlider(min=100,max=5000,step=50)] public int DeliveryFallback { get; set; }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUIDisableByCondition(typeof(CityBikesSettings), nameof(CityUnavailable))]
    [SettingsUISection("Service"), SettingsUIButton] public bool ApplyToCity
    {
        set
        {
            if (!value || CityUnavailable()) return;
            var next=new DistributionSettings {enabled=Collection,nightStart=NightStart,nightEnd=NightEnd,shortagePercent=Shortage,
                dayTargetPercent=DayTarget,nightTargetPercent=NightTarget,maxVans=MaxVans,
                vansPerStation=PerStation,maxStops=Stops,partialWaitMinutes=PartialWait,localityMetres=Locality,tripBudgetMetres=TripBudget,fallbackMetres=DeliveryFallback};
            if(!next.Valid()){StatusText="Settings not applied: the day target must exceed the shortage threshold, the night target must be at least the day target, and the start/end hours must differ.";return;}
            Pending=next;PendingLending=Lending;
        }
    }
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUISection("Status"), SettingsUIMultilineText] public string FleetStatus => StatusText;
    [SettingsUIHideByCondition(typeof(CityBikesSettings), nameof(HideAdvanced))]
    [SettingsUIDisableByCondition(typeof(CityBikesSettings), nameof(CityUnavailable))]
    [SettingsUISection("Status"), SettingsUIButton, SettingsUIConfirmation] public bool InitializeLegacyStations
    { set { if (value && !CityUnavailable()) FundRequested=true; } }
    private static CityBikesPanelUISystem? Panel()
    {
        var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
        return world != null && world.IsCreated && GameManager.instance.gameMode == Game.GameMode.Game
            ? world.GetExistingSystemManaged<CityBikesPanelUISystem>() : null;
    }

    public bool CityUnavailable() => Panel()?.CanPrepareRemoval != true;

    [SettingsUISection("Status"), SettingsUIButton, SettingsUIConfirmation,
        SettingsUIDisableByCondition(typeof(CityBikesSettings), nameof(CityUnavailable))]
    public bool PrepareRemoval
    {
        set { if (value) Panel()?.PrepareRemoval(); }
    }

    public override void SetDefaults() => ShowSaved(new DistributionSettings(), true);
    internal void ShowSaved(DistributionSettings s,bool lending)
    {Collection=s.enabled;Lending=lending;NightStart=s.nightStart;NightEnd=s.nightEnd;Shortage=s.shortagePercent;DayTarget=s.dayTargetPercent;
        NightTarget=s.nightTargetPercent;MaxVans=s.maxVans;PerStation=s.vansPerStation;Stops=s.maxStops;PartialWait=s.partialWaitMinutes;Locality=s.localityMetres;TripBudget=s.tripBudgetMetres;DeliveryFallback=s.fallbackMetres;}
    // Language packs can register after City Bikes. Add each settings source once.
    private readonly HashSet<string> _registeredLocales = new();
    internal void AddLocale()
    {
        var manager=GameManager.instance.localizationManager;
        foreach(var locale in manager.GetSupportedLocales())
        {
            if (!_registeredLocales.Add(locale)) continue;
            string T(string key,string fallback) => CityBikesLocale.Text(locale,key,fallback);
            var d=new Dictionary<string,string>{{GetSettingsLocaleID(),"City Bikes"}};
            foreach(var g in new[]{"Service","Vans","Status"})d[GetOptionGroupLocaleID(g)]=T("group."+g,g);
            void Label(string key,string label,string description){d[GetOptionLabelLocaleID(key)]=T("option."+key,label);d[GetOptionDescLocaleID(key)]=T("help."+key,description);}
            Label(nameof(Advanced),"Advanced settings","Show service controls and diagnostics. Hiding them keeps your settings.");
            Label(nameof(ResetToDefaults),"Reset to defaults","Restore lending and delivery defaults for this city. Fares, vehicles and diagnostics stay unchanged.");
            d[GetOptionWarningLocaleID(nameof(ResetToDefaults))]=T("warning.ResetToDefaults","Reset lending and delivery settings for this city?");
            Label(nameof(DiagnosticLogging),"Record support diagnostics","Write local service snapshots and rental/distribution events for troubleshooting. Off by default; remembers your choice between restarts. No data is uploaded. Test controls remain disabled in public builds.");
            Label(nameof(Lending),"Lend shared vehicles","Allow new offers from stations and public racks. Existing rentals remain protected when disabled.");

            Label(nameof(Collection),"Collect and redistribute","Run overnight collections and daytime shortage relief. Disabling drains existing cargo.");
            Label(nameof(NightStart),"Night service begins","Hour of simulation time, from 0 to 23.");
            Label(nameof(NightEnd),"Night service ends","Hour of simulation time. Vans already carrying vehicles finish their deliveries.");
            Label(nameof(Shortage),"Daytime shortage threshold (%)","Dispatch relief when available station stock falls below this percentage.");
            Label(nameof(DayTarget),"Daytime stock target (%)","Deliver toward this percentage of station capacity.");
            Label(nameof(NightTarget),"Overnight stock target (%)","Deliver toward this percentage during the night window.");
            Label(nameof(MaxVans),"Maximum active vans","Citywide limit on new tours.");
            Label(nameof(PerStation),"Vans per station","Maximum simultaneous tours dispatched by one road-connected station.");
            Label(nameof(Stops),"Pickup stops per tour","Maximum pickup locations planned before a delivery.");
            Label(nameof(PartialWait),"Partial-load wait (game minutes)","Full vans leave immediately. After this much eligible service time, half-full vans may leave. Pauses and closed service periods do not count.");
            Label(nameof(Locality),"Local collection reach (metres)","Every pickup must be within this driving distance of the round's starting area in both directions.");
            Label(nameof(TripBudget),"Normal round trip (metres)","Includes pickups, delivery and the return trip. Daytime trucks serving low-stock stations can travel up to 12 km even if this limit is lower. The same applies to direct deliveries of 8 or more vehicles to stations that stay empty.");
            Label(nameof(DeliveryFallback),"Fallback delivery reach (metres)","Search up to this distance from the vehicle for a station with free docks. One load can serve several stations.");
            Label(nameof(ApplyToCity),"Apply to this city","Save these settings with the loaded city and resume paused recovery attempts.");
            Label(nameof(TraceRentals),"Trace missing rentals","Record detailed rider and parking state for missing rentals. Requires support diagnostics and adds work each simulation tick. Resets when the game restarts.");
            Label(nameof(FleetStatus),"Fleet status","Shared stock is separate from the building's native parked-vehicle count.");
            Label(nameof(InitializeLegacyStations),"Initialize empty legacy stations","Explicitly add a finite fleet to legacy stations that have no saved fleet account. Existing unmarked old bikes are left untouched.");
            d[GetOptionWarningLocaleID(nameof(InitializeLegacyStations))]=T("warning.InitializeLegacyStations","Add a new building-capacity fleet to each quarantined legacy station? Unmarked legacy bikes cannot be reconstructed and will not be deleted.");
            d[GetOptionLabelLocaleID(nameof(PrepareRemoval))]=T("ui.prepareRemoval","Prepare for uninstall");
            d[GetOptionDescLocaleID(nameof(PrepareRemoval))]=T("ui.backup","Save a backup first. All City Bikes stations and idle vehicles will be removed. Riders without a bike of their own keep their rental. You cannot undo this.");
            d[GetOptionWarningLocaleID(nameof(PrepareRemoval))]=T("ui.confirmRemoval","Remove City Bikes from this city?") + "\n\n" +
                d[GetOptionDescLocaleID(nameof(PrepareRemoval))] + "\n\n" + T("ui.removing","Keep the simulation running until cleanup finishes.");
            foreach(var label in CollectorPresentation.Labels)d["SelectedInfoPanel.VEHICLE_STATES["+label.Key+"]"]=T("state."+label.Key,label.Value);
            d["EconomyPanel.BUDGET_SUB_ITEM[CityBikesRentalFees]"] = T("budget.CityBikesRentalFees","City Bikes rentals");
            d["EconomyPanel.BUDGET_SUB_ITEM[CityBikesFleetUpkeep]"] = T("budget.CityBikesFleetUpkeep","City Bikes fleet maintenance");
            d["EconomyPanel.BUDGET_SUB_ITEM[CityBikesStationUpkeep]"] = T("budget.CityBikesStationUpkeep","City Bikes station upkeep (Roads, estimated)");
            manager.AddSource(locale,new MemorySource(d));
        }
    }
}
