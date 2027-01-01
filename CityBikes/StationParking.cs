using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using ConnectionLane=Game.Net.ConnectionLane;
using SubLane=Game.Net.SubLane;
using SubNet=Game.Net.SubNet;
namespace Bikeshareprototype;

internal struct StationParkingCounts
{
    public int IndoorCapacity,IndoorParked,PublicCapacity,PublicParked;
}
public partial class BikeshareProbeSystem
{
    private EntityQuery _sidewalkStations;
    internal bool IsSidewalk(Entity entity)=>Live(entity)&&EntityManager.HasComponent<Game.Objects.NetObject>(entity)&&
        SidewalkStation.Layout(EntityManager,entity,World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>().SidewalkPrefabs()) != null;
    internal bool IsCityBikesStation(Entity building)=>Live(building)&&(EntityManager.HasComponent<Game.Buildings.Building>(building)||IsSidewalk(building))&&
        TryResolveProviderPrefab(building,out var prefab)&&BikeshareStationPrefabSystem.IsBikeshare(prefab.name);
    private bool IsDedicatedDock(Entity lane) => Live(lane) && EntityManager.HasComponent<Game.Net.ParkingLane>(lane) &&
        SidewalkStation.Matches(EntityManager,lane,World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>().DockLanePrefab);

    private void AddSidewalkPickups(Dictionary<Entity,List<ProviderPickup>> grouped)
    {
        var catalog=World.GetOrCreateSystemManaged<BikeshareStationPrefabSystem>();
        var stationPrefabs=catalog.SidewalkPrefabs();
        var lanePrefab=catalog.DockLanePrefab;
        if(!Live(lanePrefab)||!EntityManager.HasComponent<ParkingLaneData>(lanePrefab))return;
        var data=EntityManager.GetComponentData<ParkingLaneData>(lanePrefab);
        if(data.m_SlotInterval<=0||data.m_RoadTypes!=RoadTypes.Bicycle)return;
        using var entities=_sidewalkStations.ToEntityArray(Allocator.Temp);
        foreach(var station in entities)
        {
            if(SidewalkStation.Layout(EntityManager, station, stationPrefabs) is not { } layout ||!EntityManager.HasBuffer<SubLane>(station)||
                !EntityManager.HasComponent<Game.Objects.Attached>(station)||!Live(EntityManager.GetComponentData<Game.Objects.Attached>(station).m_Parent))continue;
            foreach(var item in EntityManager.GetBuffer<SubLane>(station,true))
            {
                var lane=item.m_SubLane;
                if(!Live(lane)||!SidewalkStation.Matches(EntityManager,lane,lanePrefab)||!EntityManager.HasComponent<Curve>(lane)||
                    !EntityManager.HasComponent<Game.Net.ParkingLane>(lane)||EntityManager.HasComponent<Game.Tools.Temp>(lane))continue;
                var parking=EntityManager.GetComponentData<Game.Net.ParkingLane>(lane);
                if((parking.m_Flags&(ParkingLaneFlags.ParkingDisabled|ParkingLaneFlags.VirtualLane|ParkingLaneFlags.SpecialVehicles))!=0)continue;
                var capacity=NetUtils.GetParkingSlotCount(EntityManager.GetComponentData<Curve>(lane),parking,data);
                if (capacity != layout.Count) continue;
                AddPickup(grouped,lane,capacity,false);
            }
        }
    }
    internal bool IsCityBikesGarage(Entity lane)=>Live(lane)&&EntityManager.HasComponent<GarageLane>(lane)&&
        EntityManager.HasComponent<ConnectionLane>(lane)&&
        EntityManager.GetComponentData<ConnectionLane>(lane).m_RoadTypes==RoadTypes.Bicycle&&BikeshareProvider(lane)!=Entity.Null;
    // Follow the same owned buffers as native parking statistics, with cycle/work bounds.
    internal StationParkingCounts StationParking(Entity building)
    {
        var counts=new StationParkingCounts();var visited=new HashSet<Entity>();var pending=new Stack<(Entity Entity,int Depth)>();
        pending.Push((building,0));
        while(pending.Count>0&&visited.Count<4096)
        {
            var item=pending.Pop();var entity=item.Entity;
            if(item.Depth>16||!Live(entity)||!visited.Add(entity))continue;
            if(EntityManager.HasComponent<GarageLane>(entity)&&EntityManager.HasComponent<ConnectionLane>(entity))
            {
                var connection=EntityManager.GetComponentData<ConnectionLane>(entity);
                if(connection.m_RoadTypes==RoadTypes.Bicycle)
                {
                    var garage=EntityManager.GetComponentData<GarageLane>(entity);
                    counts.IndoorCapacity+=garage.m_VehicleCapacity;counts.IndoorParked+=SourceOccupancy(entity);
                }
            }
            else if(EntityManager.HasComponent<Game.Net.ParkingLane>(entity)&&EntityManager.HasComponent<PrefabRef>(entity)&&EntityManager.HasComponent<Curve>(entity))
            {
                var parking=EntityManager.GetComponentData<Game.Net.ParkingLane>(entity);
                var prefab=EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
                if(Live(prefab)&&EntityManager.HasComponent<ParkingLaneData>(prefab))
                {
                    var data=EntityManager.GetComponentData<ParkingLaneData>(prefab);
                    if((data.m_RoadTypes&RoadTypes.Bicycle)!=0&&data.m_SlotInterval>0&&
                        (parking.m_Flags&(ParkingLaneFlags.VirtualLane|ParkingLaneFlags.ParkingDisabled|ParkingLaneFlags.SpecialVehicles))==0)
                    {
                        var capacity=NetUtils.GetParkingSlotCount(EntityManager.GetComponentData<Curve>(entity),parking,data);
                        if(IsDedicatedDock(entity))
                        {
                            // Shared receiving space only. Public stands never fund this fleet.
                            counts.IndoorCapacity+=capacity;
                            counts.IndoorParked+=SourceOccupancy(entity);
                            continue;
                        }
                        counts.PublicCapacity+=capacity;
                        if(EntityManager.HasBuffer<LaneObject>(entity))
                        {
                            var objects=EntityManager.GetBuffer<LaneObject>(entity,true);
                            foreach(var entry in objects)
                            {
                                var bike=entry.m_LaneObject;
                                if(Live(bike)&&!EntityManager.HasComponent<Game.Objects.Unspawned>(bike)&&EntityManager.HasComponent<ParkedCar>(bike)&&
                                    EntityManager.GetComponentData<ParkedCar>(bike).m_Lane==entity)counts.PublicParked++;
                            }
                        }
                    }
                }
            }
            if(EntityManager.HasBuffer<SubLane>(entity))foreach(var lane in EntityManager.GetBuffer<SubLane>(entity,true))pending.Push((lane.m_SubLane,item.Depth+1));
            if(EntityManager.HasBuffer<SubNet>(entity))foreach(var net in EntityManager.GetBuffer<SubNet>(entity,true))pending.Push((net.m_SubNet,item.Depth+1));
            if(EntityManager.HasBuffer<Game.Objects.SubObject>(entity))foreach(var obj in EntityManager.GetBuffer<Game.Objects.SubObject>(entity,true))pending.Push((obj.m_SubObject,item.Depth+1));
        }
        return counts;
    }
}
