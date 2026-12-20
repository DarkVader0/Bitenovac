using Bitenovac.DecompressionAlgorithms.Core.Equipment;
using Bitenovac.DecompressionCalculator.Model;

namespace Bitenovac.DecompressionCalculator.Web.Planning;

/// <summary>
/// Represents one choice in the list of what a cylinder is used for.
/// </summary>
public readonly record struct CylinderUse(CylinderPurpose Purpose, bool AlsoBailout)
{
    public static IReadOnlyList<CylinderUse> Selectable(CircuitInput circuit, double oxygenPercent) =>
    [
        .. CylinderRoles.Selectable(circuit, oxygenPercent).SelectMany(static purpose => purpose == CylinderPurpose.Diluent
            ? (CylinderUse[])[new(purpose, false), new(purpose, true)]
            : [new(purpose, false)])
    ];
}
