using System;
using System.Collections.Generic;
namespace Bikeshareprototype;

internal sealed class CityBikesStationDefinition
{
    public readonly string SourceName,PrefabName,DisplayName,IconUri,Description;
    public readonly int MenuOrder;
    // Indoor spaces in each stock building. For menu display only, never for fleet allocation.
    public readonly int IndoorCapacity;
    public string MenuDescription(string description, string capacityLabel) =>
        description + "\n" + capacityLabel.Replace("{capacity}", IndoorCapacity.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public CityBikesStationDefinition(string source,string label,string artwork,int order,int indoorCapacity,string description)
    {
        SourceName=source;
        // Retained identities deliberately match the existing saved buildings.
        PrefabName=source=="BicycleParkingHall03"?"BikesharePrototype_UndergroundStation":"BikesharePrototype_"+source;
        DisplayName="City Bikes - "+label;IconUri="coui://citybikes/"+artwork+".svg";
        MenuOrder=4000+order;IndoorCapacity=indoorCapacity;Description=description;
    }
}
internal static class CityBikesStationCatalog
{
    private const string StorageDescription="A neighborhood station offering bikes and scooters for rent.";
    private const string HubDescription="A high-capacity bike and scooter rental station.";
    public static IReadOnlyList<CityBikesStationDefinition> Stations {get;}=Array.AsReadOnly(new[]
    {
        new CityBikesStationDefinition("BicycleStorage01","Small Bicycle Storage","small-bicycle-storage",0,16,StorageDescription),
        new CityBikesStationDefinition("BicycleStorage02","Medium Bicycle Storage","medium-bicycle-storage",1,20,StorageDescription),
        new CityBikesStationDefinition("BicycleStorage03","Large Bicycle Storage","large-bicycle-storage",2,30,StorageDescription),
        new CityBikesStationDefinition("BicycleParkingHall01","Bicycle Hub","bicycle-hub",3,60,HubDescription),
        new CityBikesStationDefinition("BicycleParkingHall02","Large Bicycle Hub","large-bicycle-hub",4,270,HubDescription),
        new CityBikesStationDefinition("BicycleParkingHall03","Underground Bicycle Hub","underground-bicycle-hub",5,400,HubDescription)
    });
    public static bool TryGet(string source,out CityBikesStationDefinition station)
    {
        foreach(var candidate in Stations)if(candidate.SourceName==source){station=candidate;return true;}
        station=null!;return false;
    }
}
