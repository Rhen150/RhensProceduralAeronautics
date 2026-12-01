namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Stored compact-mount choices per gear spec (docs/parts/20_compact_mounts.md). Written by
/// `dotnet run --project tools/GearEnvelope -- --write`, which searches every catalogue gear afresh;
/// a spec not listed here is searched when first planned. Do not edit by hand.
/// </summary>
internal static class GearMountsPresets
{
    public static readonly Dictionary<string, (BraceChoice? Brace, ActChoice? Act, string Note)> Table = new()
    {
        // asm_nose
        ["GearAssemblySpec { Style = NoseForward, Size = 1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 35, Stow = Tilt, Load = 0, StrokeIn = 0, Pressure = 0, WheelScale = 0, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 100 }"] = (null,
            new ActChoice(new(11.600458f, 0f, 1.3078125f), new(11.600458f, 0.11531251f), new(24.390816f, 0f, 9.745349f), 11.995238f, 19.165642f, false, true, true),
            "brace 15.4 in at 20 deg, collar 0.9 up its band, fitting 5.6 in under the deck, 8.7 in outside the gear\u0027s box (2 tried of 1615); actuator 12.0-19.2 in, anchor at 24.4,9.7 in hung from the deck, 9.6 in outside the gear\u0027s box (6 tried of 543); level with the trunnion blocks (under the deck: pod 4.69 m, this 4.92 m)"),
        // asm_twist
        ["GearAssemblySpec { Style = TwistAft, Size = 1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 0, Stow = Tilt, Load = 0, StrokeIn = 0, Pressure = 0, WheelScale = 0, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 90 }"] = (null,
            null,
            "brace 26.7 in at 20 deg, collar 0.9 up its band, fitting -1.8 in under the deck, 5.6 in outside the gear\u0027s box (27 tried of 1900); no actuator clears any brace: the first layout kept; level with the trunnion blocks (under the deck: pod 5.55 m, this 5.55 m)"),
        // asm_trail
        ["GearAssemblySpec { Style = TrailingLink, Size = 1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 0, Stow = Tilt, Load = 0, StrokeIn = 0, Pressure = 0, WheelScale = 0, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 95 }"] = (new BraceChoice(0.9, 20, 14.196769784180935, 0.4, false, true),
            new ActChoice(new(2.3977356f, 0f, 4.153f), new(0f, 0f), new(-15.676687f, 0f, 0.424421f), 11.443236f, 18.458536f, true, true, false),
            "brace 14.2 in at 20 deg, collar 0.9 up its band, fitting -4.7 in under the deck, 20.0 in outside the gear\u0027s box (3 tried of 788); actuator 11.4-18.5 in, anchor at -15.7,0.4 in hung from the deck, 14.1 in outside the gear\u0027s box (1 tried of 128); level with the trunnion blocks (under the deck: pod 6.90 m, this 5.89 m)"),
        // asm_bogie
        ["GearAssemblySpec { Style = BogieAft, Size = 1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 0, Stow = Turn, Load = 0, StrokeIn = 0, Pressure = 0, WheelScale = 0, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 90 }"] = (null,
            new ActChoice(new(1.6134952f, 0f, 6.021646f), new(0f, 0f), new(-20.727547f, 0f, 0.9940004f), 14.718945f, 22.903967f, true, true, false),
            "brace 22.1 in at 20 deg, collar 0.9 up its band, fitting 5.3 in under the deck, 11.4 in outside the gear\u0027s box (1 tried of 1672); actuator 14.7-22.9 in, anchor at -20.7,1.0 in hung from the deck, 18.1 in outside the gear\u0027s box (1 tried of 327); level with the trunnion blocks (under the deck: pod 10.32 m, this 9.70 m)"),
        // asm_bogie6
        ["GearAssemblySpec { Style = BogieAft, Size = 1.15, SwingDeg = 0, Axles = 3, TipDeg = 35, SteerDeg = 0, Stow = Turn, Load = 0, StrokeIn = 0, Pressure = 0, WheelScale = 0, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 90 }"] = (null,
            new ActChoice(new(1.8336147f, 0f, 6.843143f), new(0f, 0f), new(-24.56208f, 0f, 1.0007422f), 17.738491f, 27.03935f, true, true, false),
            "brace 20.3 in at 20 deg, collar 0.9 up its band, fitting 13.9 in under the deck, 8.6 in outside the gear\u0027s box (1 tried of 1796); actuator 17.7-27.0 in, anchor at -24.6,1.0 in hung from the deck, 21.7 in outside the gear\u0027s box (1 tried of 381); level with the trunnion blocks (under the deck: pod 13.06 m, this 12.25 m)"),
        // asm_c5_main
        ["GearAssemblySpec { Style = BogieAft, Size = 1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 0, Stow = C5, Load = 190000, StrokeIn = 25, Pressure = 2500, WheelScale = 2.8, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 90 }"] = (new BraceChoice(0.9, 20, 30.525111197598093, 0.4, false, true),
            new ActChoice(new(2.8012967f, 0f, 10.454581f), new(0f, 0f), new(-35.976295f, 0f, 1.4640005f), 25.556728f, 39.81242f, true, true, false),
            "brace 30.5 in at 20 deg, collar 0.9 up its band, fitting 6.8 in under the deck, 13.5 in outside the gear\u0027s box (1 tried of 1352); actuator 25.6-39.8 in, anchor at -36.0,1.5 in hung from the deck, 31.8 in outside the gear\u0027s box (1 tried of 264); level with the trunnion blocks (under the deck: pod 16.99 m, this 16.76 m)"),
        // asm_c5_nose
        ["GearAssemblySpec { Style = NoseForward, Size = 1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 60, Stow = Tilt, Load = 70000, StrokeIn = 20, Pressure = 2000, WheelScale = 2.79, NoseWheels = 4, NoseAft = True, CompactMounts = True, Swing = 100 }"] = (new BraceChoice(0.9, 20, 30.178874841188748, 0.4, false, true),
            new ActChoice(new(4.2447705f, 0f, 7.352158f), new(0f, 0f), new(-30.533884f, 0f, 1.2000866f), 22.62057f, 35.325706f, true, true, false),
            "brace 30.2 in at 20 deg, collar 0.9 up its band, fitting 10.2 in under the deck, 17.2 in outside the gear\u0027s box (2 tried of 1447); actuator 22.6-35.3 in, anchor at -30.5,1.2 in hung from the deck, 32.1 in outside the gear\u0027s box (5 tried of 131); level with the trunnion blocks (under the deck: pod 9.22 m, this 9.86 m)"),
        // asm_nose_l
        ["GearAssemblySpec { Style = NoseForward, Size = 2.1, SwingDeg = 0, Axles = 2, TipDeg = 35, SteerDeg = 70, Stow = Tilt, Load = 0, StrokeIn = 0, Pressure = 0, WheelScale = 0, NoseWheels = 2, NoseAft = False, CompactMounts = True, Swing = 100 }"] = (new BraceChoice(0.9, 20, 27.28822224538756, 0.52, true, true),
            new ActChoice(new(-3.7443762f, 0f, 6.48545f), new(0f, 0f), new(-7.0560474f, 0f, 23.963516f), 17.786177f, 28.807425f, false, true, false),
            "brace 27.3 in at 20 deg, collar 0.9 up its band, fitting 9.2 in under the deck, 15.3 in outside the gear\u0027s box (3 tried of 1474); actuator 17.8-28.8 in, anchor at -7.1,24.0 in hung from the deck, 27.3 in outside the gear\u0027s box (7 tried of 487); level with the trunnion blocks (under the deck: pod 7.51 m, this 8.10 m)"),
    };
}
