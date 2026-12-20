using Bitenovac.DecompressionAlgorithms.Core.Equipment;
using Bitenovac.DecompressionAlgorithms.Core.Planning;

namespace Bitenovac.DecompressionCalculator.Model.Unit.Tests;

public sealed class BailoutPlanTests
{
    private const int Precision = 6;

    private static readonly CylinderInput Diluent = TestFactory.Cylinder(size: 3, purpose: CylinderPurpose.Diluent);
    private static readonly CylinderInput LoopOxygen = TestFactory.Cylinder(oxygenPercent: 100, size: 3, purpose: CylinderPurpose.Oxygen);
    private static readonly CylinderInput AirBailout = TestFactory.Cylinder(size: 24, startPressure: 230, purpose: CylinderPurpose.Bailout);
    private static readonly CylinderInput Nitrox50Bailout = TestFactory.Cylinder(oxygenPercent: 50, size: 11, purpose: CylinderPurpose.Bailout);

    private static DiveInput Rebreather(params CylinderInput[] bailout) =>
        TestFactory.Dive(depth: 40, minutes: 30, circuit: new ClosedCircuitInput(1.2, 1.3), cylinders: [Diluent, LoopOxygen, .. bailout]);

    private static DiveResult Calculate(DiveInput dive, PlannerSettings? settings = null) =>
        PlanCalculator.Calculate(TestFactory.Plan(dive) with { Settings = settings ?? PlannerSettings.Default(UnitSystem.Metric) }).Dives[0];

    private static Contingency Bailout(DiveResult result) =>
        result.Contingencies.Single(static contingency => contingency.Kind == ContingencyKind.Bailout);

    [Fact]
    public void Calculate_ShouldAscendOpenCircuitOnTheBailoutGas_WhenTheLoopIsLostAtTheEndOfTheLevel()
    {
        // Arrange
        var settings = PlannerSettings.Default(UnitSystem.Metric);
        var runtime = TimeSpan.FromMinutes(40 / settings.DescentRate + 30);

        // Act
        var result = Calculate(Rebreather(AirBailout, Nitrox50Bailout), settings);

        // Assert
        Assert.Equal([ContingencyKind.Extended, ContingencyKind.Bailout], result.Contingencies.Select(static contingency => contingency.Kind));
        var bailout = Bailout(result);
        Assert.True(bailout.Result.Succeeded, bailout.Result.FailureMessage);
        Assert.Equal(40, bailout.BailoutDepth, Precision);
        Assert.Equal(runtime.TotalMinutes, bailout.BailoutRuntime.TotalMinutes, Precision);
        Assert.All(bailout.Result.Profile.Where(row => row.Runtime <= bailout.BailoutRuntime), static row => Assert.StartsWith("CCR", row.Circuit, StringComparison.Ordinal));
        var ascent = bailout.Result.Profile.Where(row => row.Runtime > bailout.BailoutRuntime).ToArray();
        Assert.All(ascent, static row => Assert.Equal("OC", row.Circuit));
        Assert.Equal((SegmentKind.GasSwitch, "Air"), (ascent[0].Kind, ascent[0].Gas));
        Assert.Equal("NX50", ascent[^1].Gas);
        Assert.Equal(0, ascent[^1].EndDepth, Precision);
    }

    [Fact]
    public void Calculate_ShouldLeaveTheLoopAtTheDeepLevel_WhenTheLastLevelNeedsAShorterAscent()
    {
        // Arrange
        var settings = PlannerSettings.Default(UnitSystem.Metric);
        var dive = Rebreather(AirBailout) with { Levels = [new LevelInput(40, 30), new LevelInput(6, 60)] };

        // Act
        var bailout = Bailout(Calculate(dive, settings));

        // Assert
        Assert.Equal(40, bailout.BailoutDepth, Precision);
        Assert.Equal(40 / settings.DescentRate + 30, bailout.BailoutRuntime.TotalMinutes, Precision);
    }

    [Fact]
    public void Calculate_ShouldDrawTheAscentFromTheBailoutCylinder_WhenTheDiluentIsTheSameGas()
    {
        // Arrange
        var settings = PlannerSettings.Default(UnitSystem.Metric);

        // Act
        var result = Calculate(Rebreather(AirBailout), settings);

        // Assert
        var cylinders = Bailout(result).Result.Cylinders;
        Assert.Equal(result.Cylinders[0].GasUsed, cylinders[0].GasUsed, Precision);
        Assert.Equal(0, result.Cylinders[2].GasUsed, Precision);
        Assert.True(cylinders[2].GasUsed > 0);
    }

    [Fact]
    public void Calculate_ShouldBreatheAtTheStressedRate_WhenTheStressFactorIsDoubled()
    {
        // Arrange
        var settings = PlannerSettings.Default(UnitSystem.Metric) with { ReserveStressFactor = 1.5 };

        // Act
        var once = Bailout(Calculate(Rebreather(AirBailout), settings)).Result;
        var twice = Bailout(Calculate(Rebreather(AirBailout), settings with { ReserveStressFactor = 3 })).Result;

        // Assert
        Assert.Equal(2, twice.Cylinders[2].GasUsed / once.Cylinders[2].GasUsed, Precision);
        Assert.Equal(once.TotalRuntime, twice.TotalRuntime);
    }

    [Fact]
    public void Calculate_ShouldStartTheAscentAtOnce_WhenAGasSwitchTakesNoTime()
    {
        // Arrange
        var settings = PlannerSettings.Default(UnitSystem.Metric) with { GasSwitchMinutes = 0 };

        // Act
        var bailout = Bailout(Calculate(Rebreather(AirBailout), settings));

        // Assert
        var first = bailout.Result.Profile.First(row => row.Runtime > bailout.BailoutRuntime);
        Assert.Equal((SegmentKind.Ascent, "Air", "OC"), (first.Kind, first.Gas, first.Circuit));
    }

    [Fact]
    public void Calculate_ShouldPlanTheBailout_WhenTheRebreatherIsSemiClosed()
    {
        // Arrange
        var dive = TestFactory.Dive(circuit: new SemiClosedCircuitInput(0.1),
            cylinders: [TestFactory.Cylinder(oxygenPercent: 32, purpose: CylinderPurpose.Diluent), AirBailout]);

        // Act
        var bailout = Bailout(Calculate(dive));

        // Assert
        Assert.True(bailout.Result.Succeeded, bailout.Result.FailureMessage);
        Assert.Equal("OC", bailout.Result.Profile[^1].Circuit);
    }

    [Fact]
    public void Calculate_ShouldSayWhyTheBailoutCannotBePlanned_WhenNoBailoutCylinderIsCarried()
    {
        // Arrange
        var dive = Rebreather();

        // Act
        var result = Calculate(dive);

        // Assert
        Assert.True(result.Succeeded, result.FailureMessage);
        var bailout = Bailout(result);
        Assert.Equal("No bailout cylinder is carried.", bailout.Result.FailureMessage);
        Assert.Equal(0, bailout.BailoutDepth, Precision);
    }

    [Fact]
    public void Calculate_ShouldFailTheBailoutOnly_WhenNoBailoutGasIsBreathableAtTheLevel()
    {
        // Arrange
        var dive = Rebreather(Nitrox50Bailout);

        // Act
        var result = Calculate(dive);

        // Assert
        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.False(Bailout(result).Result.Succeeded);
    }

    [Fact]
    public void Calculate_ShouldRequireTheGasOfTheBailoutInReserve_WhenItNeedsMoreThanADirectAscent()
    {
        // Arrange
        var small = AirBailout with { Size = 5 };

        // Act
        var result = Calculate(Rebreather(small));

        // Assert
        var needed = Bailout(result).Result.Cylinders[2];
        Assert.True(needed.IsExhausted);
        Assert.Equal(needed.GasUsed, result.Cylinders[2].RequiredReserve, Precision);
        Assert.False(result.Cylinders[2].ReserveSatisfied);
        Assert.False(result.ReserveSatisfied);
    }

    [Fact]
    public void Calculate_ShouldKeepTheReserveOfTheDirectAscent_WhenATeamNeedsMoreThanTheBailout()
    {
        // Arrange
        var dive = Rebreather(AirBailout) with { Levels = [new LevelInput(20, 5)] };
        var settings = PlannerSettings.Default(UnitSystem.Metric) with { ReserveTeamSize = 10 };

        // Act
        var result = Calculate(dive, settings);

        // Assert
        Assert.True(result.Cylinders[2].RequiredReserve > Bailout(result).Result.Cylinders[2].GasUsed);
    }

    [Fact]
    public void Calculate_ShouldContinueOnTheDiluentCylinder_WhenItIsAlsoTheBailout()
    {
        // Arrange
        var shared = Diluent with { Size = 24, StartPressure = 230, AlsoBailout = true };
        var separate = Bailout(Calculate(Rebreather(AirBailout))).Result;

        // Act
        var result = Calculate(Rebreather() with { Cylinders = [shared, LoopOxygen] });

        // Assert
        var bailout = Bailout(result).Result;
        Assert.True(bailout.Succeeded, bailout.FailureMessage);
        Assert.Equal(separate.TotalRuntime, bailout.TotalRuntime);
        Assert.Equal(separate.Cylinders[0].GasUsed + separate.Cylinders[2].GasUsed, bailout.Cylinders[0].GasUsed, Precision);
        var held = 24 * bailout.Cylinders[0].StartBar;
        Assert.Equal(230 * (1 - bailout.Cylinders[0].UsedLitres * 1.01325 / held), bailout.Cylinders[0].EndPressure, 1);
        Assert.True(bailout.Cylinders[0].AlsoBailout);
        Assert.True(result.Cylinders[0].AlsoBailout);
        Assert.False(result.Cylinders[1].AlsoBailout);
    }

    [Fact]
    public void Calculate_ShouldRequireTheRestOfTheBailoutInReserve_WhenTheDiluentIsAlsoTheBailout()
    {
        // Arrange
        var shared = Diluent with { AlsoBailout = true };

        // Act
        var result = Calculate(Rebreather() with { Cylinders = [shared, LoopOxygen] });

        // Assert
        var needed = Bailout(result).Result.Cylinders[0];
        Assert.True(needed.IsExhausted);
        Assert.True(needed.Shortfall > 0);
        Assert.Equal(needed.GasUsed - result.Cylinders[0].GasUsed, result.Cylinders[0].RequiredReserve, Precision);
        Assert.False(result.Cylinders[0].ReserveSatisfied);
        Assert.False(result.ReserveSatisfied);
    }

    [Fact]
    public void Calculate_ShouldAssessTheDiluentLikeABailoutCylinder_WhenTheDirectAscentOfATeamNeedsMore()
    {
        // Arrange
        var settings = PlannerSettings.Default(UnitSystem.Metric) with { ReserveTeamSize = 10 };
        var levels = new[] { new LevelInput(20, 5) };
        var shared = Diluent with { Size = 24, StartPressure = 230, AlsoBailout = true };
        var separate = Calculate(Rebreather(AirBailout) with { Levels = levels }, settings);

        // Act
        var result = Calculate(Rebreather() with { Levels = levels, Cylinders = [LoopOxygen, shared] }, settings);

        // Assert
        Assert.Equal(separate.Cylinders[2].RequiredReserve, result.Cylinders[1].RequiredReserve, Precision);
        Assert.Equal(separate.Cylinders[2].ProjectedRemaining - result.Cylinders[1].GasUsed, result.Cylinders[1].ProjectedRemaining, Precision);
        Assert.Equal(0, result.Cylinders[0].RequiredReserve, Precision);
    }

    [Fact]
    public void Calculate_ShouldDrawOnTheBailoutCylinderFirst_WhenTheSharedDiluentIsTheSameGas()
    {
        // Arrange
        var shared = Diluent with { AlsoBailout = true };

        // Act
        var result = Calculate(Rebreather() with { Cylinders = [shared, LoopOxygen, AirBailout] });

        // Assert
        var cylinders = Bailout(result).Result.Cylinders;
        Assert.Equal(result.Cylinders[0].GasUsed, cylinders[0].GasUsed, Precision);
        Assert.True(cylinders[2].GasUsed > 0);
    }

    [Fact]
    public void Calculate_ShouldCarryTheOxygenExposureOfEarlierDives_WhenTheDiveIsNotTheFirst()
    {
        // Arrange
        var dive = Rebreather(AirBailout) with { SurfaceIntervalMinutes = 30 };
        var alone = Bailout(Calculate(dive)).Result;

        // Act
        var second = Bailout(PlanCalculator.Calculate(TestFactory.Plan(dive, dive)).Dives[1]).Result;

        // Assert
        Assert.True(second.CnsPercent > alone.CnsPercent);
    }
}
