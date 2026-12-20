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
    /// <param name="stressed">The settings of the dive, with the breathing rates of a stressed diver.</param>
    /// <returns>The dive up to the bailout and the ascent from it, and where and when the loop is left.</returns>
    /// <exception cref="InvalidOperationException">
    /// No bailout cylinder is carried, none is breathable where it is needed, or a stop never clears.
    /// </exception>
    public static (DecoPlan Plan, Depth Depth, TimeSpan Runtime) Create(IDecompressionAlgorithm algorithm, DivePlanRequest request, DivePlanSettings stressed)
    {
        Cylinder[] bailout = [.. request.Cylinders.Where(static cylinder => cylinder.Purpose == CylinderPurpose.Bailout)];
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

        // The loop never draws on a bailout cylinder and the ascent draws on nothing else, even when the
        // diluent is the same gas.
        var loopUsage = GasConsumption.Calculate(onLoop, request.Cylinders, settings);
        var bailoutUsage = new Queue<CylinderGasUsage>(GasConsumption.Calculate(ascent, bailout, stressed));
        CylinderGasUsage[] usage = [.. loopUsage.Select(used => used.Cylinder.Purpose == CylinderPurpose.Bailout ? bailoutUsage.Dequeue() : used)];

        var plan = new DecoPlan(dive, usage, Duration(dive), NoReserve(usage, settings),
            exposure.CentralNervousSystemFraction, exposure.OxygenToleranceUnits);
        return (plan, onLoop[^1].Depth, Duration(onLoop));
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
