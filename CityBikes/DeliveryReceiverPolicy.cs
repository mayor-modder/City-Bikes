using System;
using System.Collections.Generic;
namespace Bikeshareprototype;
internal sealed class DeliveryReceiverCandidate
{
    public readonly string Id;
    public readonly int Slots;
    public readonly float There,Back,Fill;
    public readonly bool DonorStock;
    public DeliveryReceiverCandidate(string id,int slots,float there,float back,float fill,bool donorStock=false)
    {Id=id;Slots=slots;There=there;Back=back;Fill=fill;DonorStock=donorStock;}
}
internal sealed class DeliveryReceiverChoice
{
    public string? Receiver;
    public int Count;
    public bool Pending,Wider;
}
internal static class DeliveryReceiverPolicy
{
    internal static bool CanUseAssigned(DistributionTour tour, DeliveryReceiverCandidate station, int cargo, float travelled) =>
        !station.DonorStock && station.Id == tour.DestinationEpoch && DistributionPolicy.CanReceiveLoad(cargo, station.Slots) &&
        Feasible(station, travelled, tour.TripBudget, tour.FallbackDistance, tour.LocalRound, tour.SearchingWiderDelivery);

    internal static DeliveryReceiverChoice ChoosePage(DistributionTour tour,IReadOnlyList<DeliveryReceiverCandidate> candidates,
        int cargo,float travelled,uint frame,bool leavingStreet=false)
    {
        var choice=Choose(candidates,tour.DestinationEpoch,cargo,travelled,tour.TripBudget,tour.FallbackDistance,tour.LocalRound,
            tour.SearchingWiderDelivery,waitForOriginal:!leavingStreet&&!tour.DeliveryReceivers.WaitExpired(frame));
        if(choice.Receiver!=null || leavingStreet)
        {
            // A street stop must leave time for the native departure path.
            // With no confirmed alternative the caller drives back to a depot.
            choice.Pending=false;
            tour.DeliveryReceivers.Reset();
            tour.SearchingWiderDelivery=false;
            return choice;
        }
        var receiverCount = tour.DeliveryReceivers.Count;
        choice.Pending=tour.DeliveryReceivers.AfterAttempt(choice.Pending,frame);
        if(!choice.Pending)
        {
            // Search all normal pages before starting the bounded fallback pass at page one.
            tour.SearchingWiderDelivery=receiverCount>0&&tour.LocalRound&&!tour.SearchingWiderDelivery;
            choice.Pending=tour.SearchingWiderDelivery;
        }
        return choice;
    }
    public static DeliveryReceiverChoice Choose(IReadOnlyList<DeliveryReceiverCandidate> candidates,string original,int cargo,float travelled,float budget,float fallback,bool local,bool wider=false,bool waitForOriginal=true)
    {
        if(cargo<=0)return new DeliveryReceiverChoice();
        // Keep a reserved destination within each tier. Prefer one complete
        // stop where possible. Otherwise choose the largest feasible drop.
        DeliveryReceiverCandidate? best = null;
        int bestCount = 0;
        float score = float.PositiveInfinity;
        bool pending = false;
        foreach (var candidate in candidates)
        {
            int count = DistributionPolicy.DeliverySize(cargo, candidate.Slots);
            if (count == 0 || candidate.DonorStock) continue;
            if (Pending(candidate, local, wider))
            {
                if (candidate.Id == original && waitForOriginal)
                    return new DeliveryReceiverChoice { Pending = true };
                pending = true;
                continue;
            }
            if (!Feasible(candidate, travelled, budget, fallback, local, wider)) continue;
            var cost = candidate.There + candidate.Fill * 200;
            bool better;
            if (best == null) better = true;
            else if ((count == cargo) != (bestCount == cargo)) better = count == cargo;
            else if ((candidate.Id == original) != (best.Id == original)) better = candidate.Id == original;
            else better = count > bestCount || count == bestCount && cost < score;
            if (!better) continue;
            best = candidate;
            bestCount = count;
            score = cost;
        }
        return best == null ? new DeliveryReceiverChoice { Pending = pending } :
            new DeliveryReceiverChoice { Receiver = best.Id, Wider = wider, Count = bestCount };
    }
    private static bool Pending(DeliveryReceiverCandidate candidate,bool local,bool wider)=>
        float.IsNaN(candidate.There)||!float.IsInfinity(candidate.There)&&local&&!wider&&float.IsNaN(candidate.Back);
    private static bool Feasible(DeliveryReceiverCandidate candidate,float travelled,float budget,float fallback,bool local,bool wider)=>
        local?DistributionPolicy.WithinDeliveryBudget(candidate.There,candidate.Back,travelled,budget,fallback,wider):
        !float.IsNaN(candidate.There)&&!float.IsInfinity(candidate.There)&&candidate.There>=0;
}
