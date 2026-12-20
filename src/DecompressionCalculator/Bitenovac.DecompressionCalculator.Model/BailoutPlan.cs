using Bitenovac.DecompressionAlgorithms.Core;
using Bitenovac.DecompressionAlgorithms.Core.Abstractions;
using Bitenovac.DecompressionAlgorithms.Core.Calculations;
using Bitenovac.DecompressionAlgorithms.Core.Equipment;
using Bitenovac.DecompressionAlgorithms.Core.Planning;
using Bitenovac.DecompressionAlgorithms.Units;

namespace Bitenovac.DecompressionCalculator.Model;

/// <summary>
/// Plans a rebreather dive whose loop is lost at its worst moment: the end of the level from which the
/// open-circuit ascent on the bailout gas takes longest.
/// </summary>
internal static class BailoutPlan
{
    /// <param name="algorithm">The decompression model.</param>
    /// <param name="request">The dive as planned on the loop.</param>
    /// <param name="carried">The cylinders of the dive as entered, in the order of the request.</param>
    /// <param name="stressed">The settings of the dive, with the breathing rates of a stressed diver.</param>
    /// <returns>The dive up to the bailout and the ascent from it, and where and when the loop is left.</returns>
    /// <exception cref="InvalidOperationException">
    /// No bailout cylinder is carried, none is breathable where it is needed, or a stop never clears.
    /// </exception>
    public static (DecoPlan Plan, Depth Depth, TimeSpan Runtime) Create(
        IDecompressionAlgorithm algorithm,
        DivePlanRequest request,
        IReadOnlyList<CylinderInput> carried,
        DivePlanSettings stressed)
    {
        // A cylinder carried only for bailout comes first, so it supplies a gas the diluent holds as well.
        int[] positions =
        [
            .. Enumerable.Range(0, carried.Count)
                .Where(position => carried[position].Purpose == CylinderPurpose.Bailout || carried[position].IsSharedDiluent)
                .OrderBy(position => carried[position].IsSharedDiluent)
        ];
        Cylinder[] bailout = [.. positions.Select(position => AsBailout(request.Cylinders[position]))];
        if (bailout.Length == 0)
        {
            throw new InvalidOperationException("No bailout cylinder is carried.");
        }

        var planned = new DivePlanner(algorithm).CreatePlan(request);
        var (onLoop, ascent) = planned.ExpandedSegments
            .Select(static (segment, index) => (segment.Kind, Count: index + 1))
            .Where(static end => end.Kind is SegmentKind.Bottom or SegmentKind.Descent)
            .Select(end => planned.ExpandedSegments.Take(end.Count).ToArray())
            .Select(segments => (OnLoop: segments, Ascent: Ascend(algorithm, request, segments, bailout)))
            .MaxBy(static candidate => Duration(candidate.Ascent));

        var settings = request.Settings;
        DiveSegment[] dive = [.. onLoop, .. ascent];
        var exposure = OxygenExposure.Calculate(dive, settings, DiveTrace.CarriedExposure(planned, settings));

        // Counted apart, because the ascent draws only on the bailout cylinders even when a diluent that is not
        // one of them holds the same gas.
        CylinderGasUsage[] usage = [.. GasConsumption.Calculate(onLoop, request.Cylinders, settings)];
        foreach (var (position, used) in positions.Zip(GasConsumption.Calculate(ascent, bailout, stressed)))
        {
            usage[position] = Continue(usage[position], used.GasUsed, settings.SurfacePressure);
        }

        var plan = new DecoPlan(dive, usage, Duration(dive), NoReserve(usage, settings),
            exposure.CentralNervousSystemFraction, exposure.OxygenToleranceUnits);
        return (plan, onLoop[^1].Depth, Duration(onLoop));
    }

    /// <summary>
    /// Assesses the reserve of a dive whose diluent is also its bailout, holding that diluent to the rule for a bailout cylinder.
    /// </summary>
    /// <param name="plan">The dive as planned on the loop.</param>
    /// <param name="request">The request it was planned from.</param>
    /// <param name="carried">The cylinders of the dive as entered, in the order of the request.</param>
    /// <returns>The plan with the reserve assessed again, or the same plan when no diluent is also a bailout.</returns>
    public static DecoPlan WithSharedDiluentReserve(DecoPlan plan, DivePlanRequest request, IReadOnlyList<CylinderInput> carried)
    {
        if (!carried.Any(static cylinder => cylinder.IsSharedDiluent))
        {
            return plan;
        }

        // The loop draws on the first cylinder of its gas when none is marked as diluent, so the shared ones come first.
        int[] positions = [.. Enumerable.Range(0, carried.Count).OrderByDescending(position => carried[position].IsSharedDiluent)];
        var assessed = ReserveGas.Calculate(
            plan.ExpandedSegments,
            [.. positions.Select(position => carried[position].IsSharedDiluent ? AsBailout(request.Cylinders[position]) : request.Cylinders[position])],
            request.Settings);
        var reserve = new ReserveGasResult(positions
            .Zip(assessed.CylinderStatuses)
            .OrderBy(static status => status.First)
            .Select(static status => status.Second));

        return new DecoPlan(plan.ExpandedSegments, plan.GasUsage, plan.TotalRuntime, reserve,
            plan.CentralNervousSystemFraction, plan.OxygenToleranceUnits);
    }

    private static Cylinder AsBailout(Cylinder cylinder) =>
        new(cylinder.Gas, cylinder.Size, cylinder.StartPressure, CylinderPurpose.Bailout);

    private static CylinderGasUsage Continue(CylinderGasUsage before, Volume used, Pressure surfacePressure)
    {
        var held = before.Cylinder.StartGasVolume(surfacePressure).InLiter;
        var total = before.GasUsed.InLiter + used.InLiter;
        return new CylinderGasUsage(
            before.Cylinder,
            Volume.FromLiter(total),
            Pressure.FromBar(before.StartPressure.InBar * Math.Max(held - total, 0) / held),
            Volume.FromLiter(Math.Max(total - held, 0)));
    }

    private static DiveSegment[] Ascend(IDecompressionAlgorithm algorithm, DivePlanRequest request, DiveSegment[] onLoop, Cylinder[] bailout)
    {
        var settings = request.Settings;
        var state = onLoop.Aggregate(algorithm.BeginDive(request), algorithm.LoadSegment);

        var depth = onLoop[^1].Depth;
        var gas = GasSelector.SelectRichestGasAt(bailout, depth.InMeter, settings.BottomPo2, settings).Gas;
        var leaveLoop = new DiveSegment(depth, settings.MinimumGasSwitchDuration, gas, SegmentKind.GasSwitch, BreathingLoop.OpenCircuit);
        state = algorithm.LoadSegment(state, leaveLoop);

        var ascent = algorithm.CalculateFinalAscent(state, new DivePlanRequest(request.Profile, bailout, settings));
        return [.. new[] { leaveLoop }.Where(static segment => segment.Duration > TimeSpan.Zero), .. ascent];
    }

    /// <remarks>The ascent is the emergency the reserve is kept for, so nothing has to be left after it.</remarks>
    private static ReserveGasResult NoReserve(IEnumerable<CylinderGasUsage> usage, DivePlanSettings settings) =>
        new(usage.Select(used => new CylinderReserveStatus(used.Cylinder, Volume.FromLiter(0),
            Volume.FromLiter(Math.Max(used.Cylinder.StartGasVolume(settings.SurfacePressure).InLiter - used.GasUsed.InLiter, 0)))));

    private static TimeSpan Duration(IEnumerable<DiveSegment> segments) =>
        segments.Aggregate(TimeSpan.Zero, static (total, segment) => total + segment.Duration);
}
