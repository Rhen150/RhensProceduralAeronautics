namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The complete gears the mod ships (docs/parts/14_gear_assemblies.md), one list for the catalogue tool
/// (tools/MeshDump) and the game (src/ProcAeroParts.Ksa): the id ("asm_" + the part's short name), the
/// label, and the spec everything (mesh, pod, doors, physics) is built from.
/// </summary>
public static class GearCatalog
{
    public static readonly (string Id, string Label, GearAssemblySpec Spec)[] Gears =
    {
        // Owner, 2026-11-22: "the small gear size is the only one without steering, that would be
        // important for smaller aircraft to add". The same rack-and-pinion collar as the wide-body
        // nose gear, 35 degrees each way. Up to 35 the rack's housing fits between the wheels where
        // they stood (0.211 m out). At 60 it pushed each wheel 23 mm further out and both tyres came
        // 17 mm through the sides of the owner's fairing, which no move of the fairing cured.
        ("asm_nose", "Nose gear, forward retracting: oleo, torque links, drag brace, actuator, rack-and-pinion steering +-35 deg, twin wheels", new(GearStyle.NoseForward, SteerDeg: 35)),
        ("asm_twist", "Fighter main gear (P-40), aft retracting: twist knuckle, drag brace on a collar, actuator", new(GearStyle.TwistAft)),
        ("asm_trail", "Turboprop main gear, forward retracting: trailing-link leg, drag brace, actuator, twin braked wheels", new(GearStyle.TrailingLink)),
        // Owner, 2026-11-19: the bogies turn a quarter as they fold (option B of three), so they stow flat.
        ("asm_bogie", "Airliner main gear, aft retracting: oleo, four-wheel bogie turned 90 deg by a rack and pinion to stow flat", new(GearStyle.BogieAft, Stow: BogieStow.Turn)),
        ("asm_bogie6", "Wide-body main gear, aft retracting: six-wheel bogie turned 90 deg to stow flat", new(GearStyle.BogieAft, Size: 1.15, Axles: 3, Stow: BogieStow.Turn)),
        // Owner, 2026-11-19: "one extra big one that is modelled after the C5A ... both nose and main".
        ("asm_c5_main", "C-5A Galaxy main gear (one of four): six wheels on a three-arm bogie, turns 90 deg inboard, folds inboard, bogie pitches in line", new(GearStyle.BogieAft, Stow: BogieStow.C5, Load: 190000, StrokeIn: 25, Pressure: 2500, WheelScale: 2.8)),
        ("asm_c5_nose", "C-5A Galaxy nose gear: four wheels on one axle, steered, folds aft", new(GearStyle.NoseForward, SteerDeg: 60, Load: 70000, StrokeIn: 20, Pressure: 2000, WheelScale: 2.79, NoseWheels: 4, NoseAft: true)),
        ("asm_nose_l", "Wide-body nose gear, forward retracting: rack-and-pinion steering +-70 deg, twin wheels", new(GearStyle.NoseForward, Size: 2.1, SteerDeg: 70)),
    };
}
