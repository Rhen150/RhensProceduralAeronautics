namespace ProcAeroParts.Ksa;

/// <summary>
/// What an air-breathing engine gives: thrust and fuel flow from the throttle and the air it flies
/// through. No game types here, so it can be run and checked on its own.
///
/// KSA (2026.11) has no engine that breathes air. Its rockets work thrust out from chamber pressure and
/// nozzle shape, and of the air around them they are told only its pressure. A jet is nothing like
/// that: its thrust comes from the air it swallows, so it falls as the air thins, changes with speed,
/// and stops where the engine cannot breathe. This is a deliberately small model of that, the usual
/// first-order one from engine performance texts, not a cycle calculation:
///
///   thrust = static thrust x (air density / sea level density) ^ DensityPower
///                          x (1 + Mach1 x M + Mach2 x M x M)         the engine's own speed curve
///                          x breathing                               0 where the air is too thin
///                          x (1 - fade above MachLimit)              0 where it is too fast
///
/// "Breathing" looks at the pressure the intake can recover, p x (1 + 0.2 M M) ^ 3.5: below
/// MinIntakePressure the burner will not stay lit. So an engine that flames out climbing can be kept
/// alight by flying faster, as real ones are.
///
/// The throttle up to DryAt works the engine from idle to full dry thrust. Above it (engines with an
/// afterburner only) the afterburner comes in, up to WetThrust at full throttle, at its own much
/// worse fuel rate.
///
/// Every number in Specs is a balance number for the owner to tune (plan step 15). They start from
/// real engines of the same size (owner, 2026-11-24: "make sure the engines have a realistic thrust
/// for their size, right now the super small engines appear overpowered"):
///
/// and then from MODERN engines of the same size (owner, 2026-11-25, of a 27 t craft that a 2 m engine of
/// 260 kN took to 300 m/s: "am i mistaken that a 2m diameter engine should be able to produce enough thrust
/// to go much faster and accelerate much quicker?", then "go ahead and adjust the engines to modern values
/// for their size ... this goes for all engines, they should have comparable performance for their size,
/// except the hybrid electric which should be on the better near to far future specs"). The first figures
/// were engines of the 1960s: the J79 (52 / 79 kN at 1 m) and the GE4 (190 / 260 kN at 2 m).
///
///   turbojet, 1 m        100 / 155 kN  today's fighter engines give about 130 kN dry and 195 kN with afterburner
///                                      for each square metre of their front (F135: 128 / 191 kN at 1.17 m; EJ200:
///                                      60 / 90 kN at 0.74 m; M88: 50 / 75 kN at 0.70 m). 1 m is 0.785 m2.
///   turbofan, 1 m        46 kN         today's airliner fans give about 58 kN for each square metre of fan
///                                      (LEAP-1A: 143 kN at 1.98 m; Trent XWB: 431 kN at 3.0 m; GE90-115B: 513 kN at 3.25 m)
///   large turbojet, 2 m  350 / 500 kN  a supersonic cruise engine by today's art: 111 / 159 kN a square metre, between
///                                      the bombers' (NK-32: 137 / 245 kN at 1.46 m) and the fighters'. Still less
///                                      standing than the turbojet for its size, and more at speed.
///   dual mode, 1 m       110 kN on air a precooled hydrogen engine gives about 140 kN for each square metre
///                                      of intake (SABRE, by its published thrust and intake); was 160
///   dual mode, 0.5 m     27.5 kN       a quarter of the 1 m engine's, as its frontal area is
///   dual mode, 2 m       440 kN        four times it
///   hybrid, 1 m          80 kN         the best lift fan flying gives 55 kN for a 1 m disc (the F-35B's: 89 kN at
///                                      1.27 m). This one is tomorrow's: half as much again. See Electrics.
///
/// The dual-mode engines' oxygen thrust is the game's own rocket sum; tools/gen_jet_xml.py sets the
/// chamber pressures so that it too goes by frontal area: 48, 192 and 768 kN.
/// </summary>
internal static class JetModel
{
    public const double SeaLevelDensity = 1.225;

    /// <param name="DryThrust">Static thrust at sea level without afterburner, N.</param>
    /// <param name="WetThrust">The same with afterburner, N. Equal to DryThrust: no afterburner.</param>
    /// <param name="DryAt">The throttle at which dry thrust is full and the afterburner starts.</param>
    /// <param name="Idle">The share of dry thrust at the lowest throttle that keeps the engine lit.</param>
    /// <param name="TsfcDry">Fuel for thrust, dry, kg per newton per second (1 lb/lbf/h is 28.3e-6).</param>
    /// <param name="TsfcWet">The same for the thrust the afterburner adds.</param>
    /// <param name="TsfcMach">How much the dry fuel rate grows a Mach number: x (1 + TsfcMach x M).</param>
    /// <param name="DensityPower">How hard thinning air cuts thrust. 1 would be in step with density; real engines lose a little less.</param>
    /// <param name="Mach1">The speed curve's M term: negative, the loss of thrust to the air's own momentum.</param>
    /// <param name="Mach2">The speed curve's M x M term: positive, what ram pressure gives back.</param>
    /// <param name="MachLimit">Thrust starts to fade above this Mach number.</param>
    /// <param name="MachFade">And is gone this much further on.</param>
    /// <param name="MinIntakePressure">The recovered pressure, Pa, under which the engine will not stay lit.</param>
    public sealed record Spec(double DryThrust, double WetThrust, double DryAt, double Idle, double TsfcDry, double TsfcWet, double TsfcMach,
        double DensityPower, double Mach1, double Mach2, double MachLimit, double MachFade, double MinIntakePressure);

    // One job each, and one plain weakness (agreed with the owner, 2026-11-25: "we have 4 or 5 different
    // types of engines. how should we make each of them unique? I'm thinking the levers to pull are mainly
    // efficiency, thrust curve falloff, TWR and fuel type", and of what follows, "i like your suggestions").
    // Height is a fifth lever (DensityPower).
    //
    //   engine           job                 fuel                   fuel rate          falloff                              thrust to weight
    //   turbofan         long-range cruise   kerosene               best by far, 10    gentle to Mach 0.95, good up high    worst, about 4
    //   hybrid           lifting, VTOL       kerosene and battery   middling, 19       strong standing, steepest with       best on air, 10.5
    //                                                                                  speed and with height
    //   turbojet         sprinting           kerosene               24 dry, 56 wet,    holds to Mach 2.2                    6 dry, 9.5 wet
    //                                                               and worse with speed
    //   large turbojet   supersonic cruise   methane                34 at any speed:   thrust RISES with speed to Mach 2.7  7 dry, 10 wet
    //                                                               poor slow, the best past Mach 1
    //   dual mode        spaceplane          hydrogen (and oxygen)  thirsty, 34        the only one past Mach 3, and in     5 on air, 9 on oxygen
    //                                                                                  vacuum
    //
    // Before this the fan and the hybrid were the same engine twice (both kerosene, both done by Mach 0.85,
    // the hybrid ahead on thrust and on weight), and the large turbojet was the small one bigger, burning
    // more for its thrust at every speed.
    /// <summary>
    /// An engine's name as the player knows it, from its kind: "TJM2-500 Leopard" (owner, 2026-11-25: "can you
    /// come up with names for all of the engines?", then "what about rodent names for the small ones, small cat
    /// names, medium cats and big cats for the big ones?", then "lets also use designations like TJA1-200 to
    /// indicate 1m at 200KN"). The family's letters, the width in metres, the greatest static thrust in
    /// kilonewtons (Specs' WetThrust), and an animal that goes by the size: tools/gen_jet_xml.py has the scheme
    /// and the reasons, and writes the same names into the parts list. Keep the two in step.
    /// </summary>
    public static string Title(string kind)
    {
        string family = kind.Split('_')[0], size = kind.Contains('_') ? kind[(kind.IndexOf('_') + 1)..] : "";
        // the plain kind is each family's first engine: 1 m, but 2 m for the methane turbojet, whose 1 m one is "mid"
        int tenths = size switch { "small" => 5, "mid" => 10, "large" => 20, "huge" => 30, _ => family == "bigjet" ? 20 : 10 };
        int tier = tenths switch { 5 => 0, 10 => 1, 20 => 2, _ => 3 };
        (string letters, string[] animals) = family switch
        {
            "turbojet" => ("TJA", new[] { "Chipmunk", "Caracal", "Cheetah", "Lion" }),
            "turbofan" => ("TFC", new[] { "Dormouse", "Lynx", "Cougar", "Tiger" }),
            "bigjet" => ("TJM", new[] { "Marmot", "Bobcat", "Leopard", "Sabretooth" }),
            "combined" => ("DMR", new[] { "Chinchilla", "Margay", "Irbis", "Sphinx" }),
            "hybrid" => ("HEF", new[] { "Jerboa", "Serval", "Panther", "Jaguar" }),
            _ => ("JET", new[] { kind, kind, kind, kind }),
        };
        double kn = Specs.TryGetValue(kind, out Spec? spec) ? spec.WetThrust / 1000.0 : 0.0;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{letters}{tenths / 10.0:0.#}-{Math.Round(kn, MidpointRounding.AwayFromZero):0} {animals[tier]}");
    }

    public static readonly Dictionary<string, Spec> Specs = new()
    {
        // A fighter engine of today, 1 m across: 100 kN dry, 155 kN with afterburner, good to about Mach 2.2. Its fuel rate grows fast with
        // speed (0.40 a Mach number): past Mach 1 the large turbojet is the thriftier.
        ["turbojet"] = new Spec(100e3, 155e3, 0.8, 0.06, 24e-6, 56e-6, 0.40, 0.75, -0.25, 0.30, 2.2, 0.4, 9e3),
        // A 1 m high-bypass fan, the cruiser: by far the thriftiest, it loses thrust gently with speed (three
        // quarters left at Mach 0.8) and with height (0.70), and runs to Mach 0.95. Heavy for its thrust.
        ["turbofan"] = new Spec(46e3, 46e3, 1.0, 0.07, 10e-6, 10e-6, 0.85, 0.70, -0.40, 0.10, 0.95, 0.20, 9e3),
        // Air mode of the dual-mode engine: hydrogen, precooled, to about Mach 5.2. Its oxygen mode is a stock rocket.
        ["combined"] = new Spec(110e3, 110e3, 1.0, 0.08, 34e-6, 34e-6, 0.10, 0.70, -0.10, 0.12, 5.2, 0.5, 6e3),
        // The same engine at half and at twice the size: thrust by frontal area, everything else the same.
        ["combined_small"] = new Spec(27.5e3, 27.5e3, 1.0, 0.08, 34e-6, 34e-6, 0.10, 0.70, -0.10, 0.12, 5.2, 0.5, 6e3),
        ["combined_large"] = new Spec(440e3, 440e3, 1.0, 0.08, 34e-6, 34e-6, 0.10, 0.70, -0.10, 0.12, 5.2, 0.5, 6e3),
        // The hybrid: a fan with an electric motor on its shaft and a small gas core. Very good thrust
        // standing still, falling away steadily with speed and gone a little past Mach 0.9; no afterburner.
        // Its fuel rate is 19 against the turbojet's 24. What the electricity does is in Electrics.
        // The lifter: the most thrust standing still for its size and its weight, and the steepest fall with
        // speed (half gone by Mach 0.8) and with height (in step with the air's density, 1.0).
        ["hybrid"] = new Spec(80e3, 80e3, 1.0, 0.04, 19e-6, 19e-6, 0.50, 1.00, -0.70, 0.15, 0.85, 0.15, 11e3),
        // The same engine at half and at twice the size (owner, 2026-11-25: "make sure to make different scale ones"): thrust by frontal area.
        ["hybrid_small"] = new Spec(20e3, 20e3, 1.0, 0.04, 19e-6, 19e-6, 0.50, 1.00, -0.70, 0.15, 0.85, 0.15, 11e3),
        ["hybrid_large"] = new Spec(320e3, 320e3, 1.0, 0.04, 19e-6, 19e-6, 0.50, 1.00, -0.70, 0.15, 0.85, 0.15, 11e3),
        // The supersonic cruiser, on methane, 2 m across. Less standing thrust for its size than the turbojet, and
        // its thrust RISES with speed: 1.26 times at Mach 2, 1.6 times at its Mach 2.7. Its fuel rate does not
        // grow with speed at all: 34 against the small turbojet's 24 standing still, and against that
        // engine's 34 at Mach 1 and 43 at Mach 2.
        ["bigjet"] = new Spec(350e3, 500e3, 0.8, 0.06, 34e-6, 50e-6, 0.0, 0.72, -0.15, 0.14, 2.9, 0.5, 9e3),
        // The 3 m engines, for KSA's largest tanks: each family's 2 m engine with 2.25 times the frontal area and the thrust.
        ["bigjet_huge"] = new Spec(787.5e3, 1125e3, 0.8, 0.06, 34e-6, 50e-6, 0.0, 0.72, -0.15, 0.14, 2.9, 0.5, 9e3),
        ["combined_huge"] = new Spec(990e3, 990e3, 1.0, 0.08, 34e-6, 34e-6, 0.10, 0.70, -0.10, 0.12, 5.2, 0.5, 6e3),
        ["hybrid_huge"] = new Spec(720e3, 720e3, 1.0, 0.04, 19e-6, 19e-6, 0.50, 1.00, -0.70, 0.15, 0.85, 0.15, 11e3),
        // Every family at every size (owner, 2026-11-25: "all engines and air intakes should be available at all
        // sizes"). The sizes the turbojet, the turbofan and the large turbojet did not have: thrust by frontal
        // area (a quarter at 0.5 m, four times at 2 m, nine times at 3 m), everything else its family's.
        ["turbojet_small"] = new Spec(25e3, 38.75e3, 0.8, 0.06, 24e-6, 56e-6, 0.40, 0.75, -0.25, 0.30, 2.2, 0.4, 9e3),
        ["turbojet_large"] = new Spec(400e3, 620e3, 0.8, 0.06, 24e-6, 56e-6, 0.40, 0.75, -0.25, 0.30, 2.2, 0.4, 9e3),
        ["turbojet_huge"] = new Spec(900e3, 1395e3, 0.8, 0.06, 24e-6, 56e-6, 0.40, 0.75, -0.25, 0.30, 2.2, 0.4, 9e3),
        ["turbofan_small"] = new Spec(11.5e3, 11.5e3, 1.0, 0.07, 10e-6, 10e-6, 0.85, 0.70, -0.40, 0.10, 0.95, 0.20, 9e3),
        ["turbofan_large"] = new Spec(184e3, 184e3, 1.0, 0.07, 10e-6, 10e-6, 0.85, 0.70, -0.40, 0.10, 0.95, 0.20, 9e3),
        ["turbofan_huge"] = new Spec(414e3, 414e3, 1.0, 0.07, 10e-6, 10e-6, 0.85, 0.70, -0.40, 0.10, 0.95, 0.20, 9e3),
        // the methane cruiser at 0.5 and 1 m: a sixteenth and a quarter of the 2 m engine's thrust
        ["bigjet_small"] = new Spec(21.875e3, 31.25e3, 0.8, 0.06, 34e-6, 50e-6, 0.0, 0.72, -0.15, 0.14, 2.9, 0.5, 9e3),
        ["bigjet_mid"] = new Spec(87.5e3, 125e3, 0.8, 0.06, 34e-6, 50e-6, 0.0, 0.72, -0.15, 0.14, 2.9, 0.5, 9e3),
    };

    /// <summary>
    /// The electric side of an engine that has one (the hybrid). Owner, 2026-11-24: "it can turn on and
    /// off super quickly, so for VTOL it'd be ideal", "mach 0.9 for the thrust curve ... mach 1.2 only
    /// when it has excess electricity for boost", "it can still operate so long as there is
    /// electrical power". And of the first numbers, which were priced against the game's own
    /// batteries (100, 400 and 800 W): "make the numbers realistic" (2026-11-25).
    ///
    /// So these are an engineer's numbers. A ducted fan 1 m across giving 50 kN standing still puts
    /// about 5.8 MW into the air (thrust ^ 1.5 / sqrt(4 x air density x fan area)), which is about
    /// 7 MW at its shaft. The engine has a gas core and an electric motor on the one fan shaft.
    ///
    ///   - The core gives the whole 7 MW: full thrust on fuel alone, for as long as there is fuel.
    ///     (First it was given 4.1 MW, with the motor making up the rest from the battery. That
    ///     engine gave its full thrust for the half minute its battery lasted and 70 % after, and
    ///     the test flyer came down on it: not the "very good static thrust" that was asked for.)
    ///   - The motor is rated 2.9 MW. By itself, with no fuel, that gives 56 % of full thrust (a
    ///     fan's thrust goes with its power to the 2/3) for as long as the battery lasts.
    ///   - A boost drives the fan with the motor on top of the core, for the run past Mach 0.9.
    ///   - Whenever the core has power to spare (anything under full throttle) it turns the motor
    ///     as a generator and charges the battery, at up to 2 MW, and burns the fuel for it.
    ///   - Fuel goes with the core's power: the thrust's own, and more while it is charging.
    ///   - Every power here falls with the air's density as the thrust does.
    ///
    /// KSA's stock batteries hold 1 to 30 kJ, which is ten thousandths of a second of this, so the
    /// engine carries its own, on a circuit of its own (tools/gen_jet_xml.py). The pack is 100 kg of
    /// the 1 m engine's 780 kg, and its cells are tomorrow's, not today's (owner, 2026-11-25: "for
    /// electricity just do what you think would be realistic in near or far future tech"): 1 kWh a
    /// kilogram, the figure lithium-air cells are worked toward, four times a good lithium-ion
    /// cell of the 2020s. So 100 kWh, 360 MJ: two minutes on electricity alone at full thrust, or
    /// four of boost. Such cells take charge faster too: 2 MW from the core, three minutes from
    /// flat. The motor's 2.9 MW in about 150 kg (20 kW a kilogram) is the superconducting class.
    ///
    /// 2026-11-25: the figures above are the first engine's, of 50 kN. The engine now gives 80 kN at 1 m
    /// (JetModel.Specs has why), and a fan's power goes with its thrust to the 3/2, so every power is 2.024
    /// times as much: 14.2 MW at the shaft and from the core, a 5.9 MW motor, 2.9 MW of boost, 4.05 MW of
    /// charging. The pack is 202 kWh (729 MJ) in the same 100 kg, 2 kWh a kilogram, on the way to
    /// lithium-air's 3.5 in theory, and the motor 40 kW a kilogram. Every share and every time above is as
    /// it was: 56 % of full thrust on the motor alone, two minutes of it, four of boost, three to charge.
    /// </summary>
    /// <param name="FanW">Shaft power at full static thrust at sea level, W.</param>
    /// <param name="CoreW">What the gas core gives of that, W.</param>
    /// <param name="MotorW">The electric motor's rating, W.</param>
    /// <param name="BoostW">Drawn on top while boosting, W.</param>
    /// <param name="ChargeW">The most the core charges the batteries at, W.</param>
    /// <param name="ChargeEfficiency">Shaft power to stored energy.</param>
    /// <param name="BoostMachLimit">Where the thrust starts to fade while boosting, in place of the spec's MachLimit.</param>
    /// <param name="ExcessCharge">"Excess electricity": the batteries it can reach are fuller than this, 0 to 1.</param>
    /// <param name="RestartCharge">Run flat, the motor stays off until the batteries are back to this, so it does not flicker.</param>
    /// <param name="SpoolPerSecond">How fast it follows the throttle, per second: the motor, not a turbine's inertia.</param>
    /// <param name="PushX">Where the motor's own push acts, metres along the engine from its front face: the flaps' hinge line.</param>
    public sealed record Electric(double FanW, double CoreW, double MotorW, double BoostW, double ChargeW, double ChargeEfficiency,
        double BoostMachLimit, double ExcessCharge, double RestartCharge, double SpoolPerSecond, double PushX)
    {
        /// <summary>The share of its thrust left with no electricity at all: the core turning the fan by itself.</summary>
        public double NoPowerShare => Math.Pow(CoreW / FanW, 2.0 / 3.0);
        /// <summary>The share of its thrust the motor gives by itself, with no fuel.</summary>
        public double OnlyShare => Math.Pow(MotorW / FanW, 2.0 / 3.0);
    }

    public static readonly Dictionary<string, Electric> Electrics = new()
    {
        // Boosting, the fade starts at Mach 1.1 and the thrust is gone by 1.25: about Mach 1.2 in level flight.
        // 2026-11-25: thrust up from 50 to 80 kN at 1 m (the owner: "on the better near to far future specs"). A fan's
        // power goes with its thrust to the 3/2, so every power here is 2.024 times what it was (7.0, 7.0, 2.9, 1.45
        // and 2.0 MW), and the batteries with them (tools/gen_jet_xml.py), so each still lasts as long as it did.
        ["hybrid"] = new Electric(14.17e6, 14.17e6, 5.87e6, 2.935e6, 4.05e6, 0.9, 1.10, 0.30, 0.05, 5.0, -1.96),
        // the other sizes: every power by frontal area, as the thrust is (their batteries are in tools/gen_jet_xml.py, by the engine's mass)
        ["hybrid_small"] = new Electric(3.5425e6, 3.5425e6, 1.4675e6, 0.73375e6, 1.0125e6, 0.9, 1.10, 0.30, 0.05, 5.0, -0.98),
        ["hybrid_large"] = new Electric(56.68e6, 56.68e6, 23.48e6, 11.74e6, 16.2e6, 0.9, 1.10, 0.30, 0.05, 5.0, -3.92),
        ["hybrid_huge"] = new Electric(127.53e6, 127.53e6, 52.83e6, 26.415e6, 36.45e6, 0.9, 1.10, 0.30, 0.05, 5.0, -5.88),
    };

    /// <summary>An engine's spec as its electricity leaves it: weaker with none, faster with a boost.</summary>
    public static Spec With(Spec s, Electric e, bool powered, bool boost)
    {
        double share = powered ? 1.0 : e.NoPowerShare;
        return s with { DryThrust = s.DryThrust * share, WetThrust = s.WetThrust * share, MachLimit = powered && boost ? e.BoostMachLimit : s.MachLimit };
    }

    /// <summary>
    /// An electric engine's spec for its motor turning the fan with no fire in the core. A fan moves
    /// whatever gas it is in and needs no oxygen, so nothing here flames out: the thin-air limit
    /// (MinIntakePressure) is gone, and the thrust goes by the gas's density alone. Owner, 2026-11-25:
    /// "the hybrid shouldn't need air when on battery. if it's on mars it should still work as if it
    /// was in a higher earth atmosphere". Its top-speed fade stays: that is the fan, not the fire.
    /// The thrust this gives is to be multiplied by Electric.OnlyShare.
    /// </summary>
    public static Spec MotorAlone(Spec s, Electric e) => With(s, e, true, false) with { MinIntakePressure = 0.0 };

    /// <summary>
    /// The air an engine is in. Speed is through the air, m/s. Supply is the share of the air it wants
    /// that the craft's intakes give it, 0 to 1 (AirSupply): 1 where nothing says otherwise.
    /// </summary>
    public readonly record struct Air(double Density, double Pressure, double SpeedOfSound, double Speed, double Supply = 1.0)
    {
        public double Mach => SpeedOfSound > 1.0 ? Speed / SpeedOfSound : 0.0;
    }

    /// <param name="Thrust">N.</param>
    /// <param name="Flow">Fuel, kg/s.</param>
    /// <param name="Afterburner">0 to 1: how far the afterburner is in.</param>
    /// <param name="Breathing">0 to 1: 0 flamed out, 1 breathing freely.</param>
    public readonly record struct Output(double Thrust, double Flow, double Afterburner, double Breathing);

    private static double Smooth(double lo, double hi, double x)
    {
        double t = Math.Clamp((x - lo) / (hi - lo), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    // The air intakes (owner, 2026-11-25: "what if we just did the KSP rule of air intakes anywhere provide
    // oxygen as a continous resource so long as it's in the atmosphere"). Every intake on the craft, the
    // simple intake parts and the procedural ducts alike, adds its face area to one supply. Every jet
    // burning fuel in air wants its own face area, less at part throttle. Where the intakes cover what is
    // wanted nothing changes; where they fall short every such engine loses thrust, and burns less, in
    // proportion. No intake at all is no thrust. So a 1 m intake feeds one 1 m engine or four 0.5 m ones,
    // and it does not matter where on the craft it is.
    //
    // Two engines can do without. The dual mode goes over to its oxygen where it cannot breathe, as it
    // does in thin air. The hybrid's motor needs no air to burn (MotorAlone), so on its battery it runs
    // with no intake (the owner again: "the hybrid shouldn't need air when on battery").
    //
    // The count is kept here, in the mod's own engine model, and is not a resource of the game's: that
    // would want tanks, pipes and crossfeed rules to behave, for the same result on the screen.

    /// <summary>The intake area a jet wants at this throttle, m2: its face at full dry thrust, the idle's share at the lowest. The afterburner takes no more air.</summary>
    public static double AirDemand(Spec s, double faceArea, double throttle) =>
        throttle <= 1e-4 ? 0.0 : faceArea * (s.Idle + (1.0 - s.Idle) * Math.Clamp(throttle / s.DryAt, 0.0, 1.0));

    /// <summary>The share of the air wanted that the intakes give, 0 to 1.</summary>
    public static double AirSupply(double intakeArea, double demandArea) =>
        demandArea <= 1e-9 ? 1.0 : Math.Clamp(intakeArea / demandArea, 0.0, 1.0);

    /// <summary>How well the engine can breathe this air, 0 to 1: the thin-air flame-out, the top-speed fade and what the intakes supply, together.</summary>
    public static double Breathing(Spec s, Air air)
    {
        if (air.Density <= 1e-7 || air.Pressure <= 0.0) return 0.0;
        double m = air.Mach;
        double recovered = air.Pressure * Math.Pow(1.0 + 0.2 * m * m, 3.5);
        // no limit: nothing to keep alight, and no air needed to burn in (MotorAlone)
        double lit = s.MinIntakePressure > 0.0 ? Smooth(0.75 * s.MinIntakePressure, 1.25 * s.MinIntakePressure, recovered) * Math.Clamp(air.Supply, 0.0, 1.0) : 1.0;
        return lit * (1.0 - Smooth(s.MachLimit, s.MachLimit + s.MachFade, m));
    }

    public static Output Compute(Spec s, double throttle, Air air)
    {
        if (throttle <= 1e-4) return default;
        double breathing = Breathing(s, air);
        if (breathing <= 0.0) return new Output(0.0, 0.0, 0.0, 0.0);
        double m = air.Mach;
        double lapse = Math.Pow(air.Density / SeaLevelDensity, s.DensityPower) * Math.Max(0.0, 1.0 + s.Mach1 * m + s.Mach2 * m * m) * breathing;
        double dry = Math.Clamp(throttle / s.DryAt, 0.0, 1.0);
        double wet = s.WetThrust > s.DryThrust && s.DryAt < 1.0 ? Math.Clamp((throttle - s.DryAt) / (1.0 - s.DryAt), 0.0, 1.0) : 0.0;
        double dryThrust = s.DryThrust * lapse * (s.Idle + (1.0 - s.Idle) * dry);
        double wetThrust = (s.WetThrust - s.DryThrust) * lapse * wet;
        double flow = dryThrust * s.TsfcDry * (1.0 + s.TsfcMach * m) + wetThrust * s.TsfcWet;
        return new Output(dryThrust + wetThrust, flow, wet, breathing);
    }

    /// <summary>
    /// A few things that must hold whatever the numbers are tuned to. Run once at load and logged
    /// (JetParts.Load): a spec edited into nonsense shows there, not as a craft that will not fly.
    /// </summary>
    public static List<string> SelfCheck()
    {
        var bad = new List<string>();
        var sea = new Air(1.225, 101325.0, 340.3, 0.0);
        var high = new Air(0.364, 22632.0, 295.1, 0.0);             // 11 km
        var space = new Air(0.0, 0.0, 0.0, 2000.0);
        var mars = new Air(0.017, 610.0, 240.0, 0.0);               // the ground on Mars: carbon dioxide at a 170th of an atmosphere
        foreach (var (name, s) in Specs)
        {
            double whole = Compute(s, 1.0, sea).Thrust, half = Compute(s, 1.0, sea with { Supply = 0.5 }).Thrust;
            if (Compute(s, 1.0, sea with { Supply = 0.0 }).Thrust > 0.0) bad.Add($"{name}: it gives thrust with no air intake");
            if (Math.Abs(half - 0.5 * whole) > 1.0) bad.Add($"{name}: with half the air it wants it gives {half:F0} N, not half its {whole:F0}");
            if (Math.Abs(Compute(s, 1.0, sea with { Supply = 0.5 }).Flow - 0.5 * Compute(s, 1.0, sea).Flow) > 1e-6) bad.Add($"{name}: with half the air it does not burn half the fuel");
            if (Math.Abs(AirDemand(s, 2.0, 1.0) - 2.0) > 1e-9 || AirDemand(s, 2.0, 0.0) != 0.0 || !(AirDemand(s, 2.0, 0.3) < 2.0)) bad.Add($"{name}: its air demand is not its face at full throttle and less below");
        }
        if (AirSupply(0.0, 1.0) != 0.0 || AirSupply(3.0, 1.0) != 1.0 || Math.Abs(AirSupply(1.0, 4.0) - 0.25) > 1e-12 || AirSupply(0.0, 0.0) != 1.0) bad.Add("air supply: not the intakes' share of what is wanted");
        foreach (var (name, e) in Electrics)
        {
            Spec s = Specs[name], alone = MotorAlone(s, e);
            if (Compute(s, 1.0, mars).Thrust > 0.0) bad.Add($"{name}: its core burns on Mars");
            double want = e.OnlyShare * s.DryThrust * Math.Pow(mars.Density / SeaLevelDensity, s.DensityPower);
            double got = e.OnlyShare * Compute(alone, 1.0, mars).Thrust;
            if (!(got > 0.0) || Math.Abs(got - want) > 0.01 * want) bad.Add($"{name}: on its motor on Mars it gives {got:F0} N, not the {want:F0} N its density allows");
            if (Compute(alone, 1.0, space).Thrust > 0.0) bad.Add($"{name}: its motor gives thrust with no gas at all");
            if (Math.Abs(Compute(alone, 1.0, sea with { Supply = 0.0 }).Thrust - s.DryThrust) > 1.0) bad.Add($"{name}: its motor wants an air intake");
            if (Math.Abs(Compute(alone, 1.0, sea).Thrust - s.DryThrust) > 1.0) bad.Add($"{name}: its motor-alone spec is not its own at sea level");
        }
        foreach (var (name, s) in Specs)
        {
            Output full = Compute(s, 1.0, sea), dry = Compute(s, s.DryAt, sea), idle = Compute(s, 0.01, sea);
            if (Math.Abs(full.Thrust - s.WetThrust) > 1.0) bad.Add($"{name}: full throttle at rest on the ground gives {full.Thrust:F0} N, not its {s.WetThrust:F0}");
            if (Math.Abs(dry.Thrust - s.DryThrust) > 1.0) bad.Add($"{name}: full dry throttle gives {dry.Thrust:F0} N, not its {s.DryThrust:F0}");
            if (!(idle.Thrust > 0.0 && idle.Thrust < 0.2 * s.DryThrust)) bad.Add($"{name}: idle thrust {idle.Thrust:F0} N");
            if (!(Compute(s, 1.0, high).Thrust < 0.6 * full.Thrust)) bad.Add($"{name}: no thrust lost by 11 km");
            if (Compute(s, 1.0, space).Thrust != 0.0 || Compute(s, 1.0, space).Flow != 0.0) bad.Add($"{name}: thrust or fuel flow with no air");
            if (Compute(s, 0.0, sea).Thrust != 0.0) bad.Add($"{name}: thrust with the throttle shut");
            if (Compute(s, 1.0, sea with { Speed = (s.MachLimit + s.MachFade + 0.1) * 340.3 }).Thrust != 0.0) bad.Add($"{name}: thrust past its top speed");
            if (!(full.Flow > 0.0 && full.Thrust / full.Flow / 9.80665 > 500.0)) bad.Add($"{name}: specific impulse at rest {full.Thrust / Math.Max(full.Flow, 1e-9) / 9.80665:F0} s");
            if (Electrics.TryGetValue(name, out var e))
            {
                var fast = sea with { Speed = 1.15 * 340.3 };
                if (Compute(With(s, e, true, false), 1.0, fast).Thrust != 0.0) bad.Add($"{name}: thrust at Mach 1.15 without a boost");
                if (!(Compute(With(s, e, true, true), 1.0, fast).Thrust > 0.0)) bad.Add($"{name}: no thrust at Mach 1.15 with a boost");
                if (!(e.OnlyShare > 0.3 && e.OnlyShare < 0.9)) bad.Add($"{name}: on electricity alone it gives {100 * e.OnlyShare:F0} % of its thrust");
            }
        }
        if (Specs["turbojet"].TsfcDry <= Specs["hybrid"].TsfcDry) bad.Add("hybrid: not thriftier than the turbojet");
        // the roles (see the table over Specs): each engine has to be the one to pick somewhere
        if (Specs["hybrid"].TsfcDry <= Specs["turbofan"].TsfcDry) bad.Add("turbofan: not the thriftiest");
        var mach2 = new Air(0.20, 12000.0, 295.1, 2.0 * 295.1);       // Mach 2 at about 15 km
        Output small2 = Compute(Specs["turbojet"], 0.8, mach2), large2 = Compute(Specs["bigjet"], 0.8, mach2);
        if (!(large2.Flow / large2.Thrust < small2.Flow / small2.Thrust)) bad.Add("large turbojet: not the thriftier of the two at Mach 2");
        if (!(Compute(Specs["bigjet"], 1.0, sea with { Speed = 2.0 * 340.3 }).Thrust > Specs["bigjet"].WetThrust)) bad.Add("large turbojet: its thrust does not rise with speed");
        var slow = sea with { Speed = 0.8 * 340.3 };
        if (!(Compute(Specs["hybrid"], 1.0, slow).Thrust / Specs["hybrid"].DryThrust < Compute(Specs["turbofan"], 1.0, slow).Thrust / Specs["turbofan"].DryThrust))
            bad.Add("hybrid: it does not lose thrust with speed faster than the turbofan");
        return bad;
    }
}

/// <summary>
/// When a jet leaves a contrail. Owner, 2026-11-24: "for the turbofan though lets try and think of a
/// system that might interact with the cloud system to make contrails if the conditions are right
/// (but not always)".
///
/// A contrail is the exhaust's water freezing, and it lasts only where the air is already nearly
/// saturated. So two things have to hold:
///
///   cold    the air is below -40 C (233.15 K), the usual threshold for kerosene exhaust at cruise
///           height. This alone keeps contrails off the ground and out of warm low air: on Earth it
///           is first that cold about 8.5 km up. Methane and hydrogen exhaust trail in slightly
///           warmer air (ColdFor), so a little lower.
///   humid   KSA (2026.11) gives the air a temperature, pressure and density but no humidity, and its
///           clouds are drawn on the graphics card, where code cannot ask whether one is here. What
///           it does give is each cloud layer's bottom and top height. So humidity here is a made-up
///           field: a smooth pattern of patches about 80 km across that drifts slowly (a patch
///           passes in about 40 minutes), raised by HumidNearCloud at heights within NearCloudM of a
///           cloud layer, where the air is damp. A trail forms where it is over Threshold.
///
/// With these numbers a jet in cold air trails about half the time away from the cloud levels and
/// about three quarters of the time at them, in stretches, as real ones do: it flies into and out
/// of trailing air. The field depends only on where and when, so two craft side by side agree.
/// No game types here.
/// </summary>
internal static class JetContrail
{
    public const double ColdK = 233.15, PatchM = 80e3, DriftS = 2400.0, NearCloudM = 1500.0, HumidNearCloud = 0.25, Threshold = 0.5;

    private static double Hash(long x, long y, long z)
    {
        ulong h = unchecked((ulong)(x * 73856093L) ^ (ulong)(y * 19349663L) ^ (ulong)(z * 83492791L));
        h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
        return (h & 0xFFFFFF) / (double)0xFFFFFF;
    }

    /// <summary>A smooth pattern, 0 to 1, with features one unit across.</summary>
    public static double Noise(double x, double y, double z)
    {
        long ix = (long)Math.Floor(x), iy = (long)Math.Floor(y), iz = (long)Math.Floor(z);
        double fx = x - ix, fy = y - iy, fz = z - iz;
        static double S(double t) => t * t * (3.0 - 2.0 * t);
        double u = S(fx), v = S(fy), w = S(fz), sum = 0.0;
        for (int dx = 0; dx < 2; dx++)
            for (int dy = 0; dy < 2; dy++)
                for (int dz = 0; dz < 2; dz++)
                    sum += Hash(ix + dx, iy + dy, iz + dz) * (dx == 0 ? 1 - u : u) * (dy == 0 ? 1 - v : v) * (dz == 0 ? 1 - w : w);
        return sum;
    }

    /// <param name="x">Where, in the body's own turning frame, metres from its centre.</param>
    /// <param name="seconds">The game's clock.</param>
    /// <param name="altitude">Height over the body's mean radius, m.</param>
    /// <param name="layers">Each cloud layer's bottom and top height, m.</param>
    public static double Humidity(double x, double y, double z, double seconds, double altitude, IReadOnlyList<(double Bottom, double Top)> layers)
    {
        double drift = seconds / DriftS;
        // two sizes of patch laid over each other, so the edges are not all the same shape
        double h = 0.7 * Noise(x / PatchM + drift, y / PatchM, z / PatchM) + 0.3 * Noise(x / (0.31 * PatchM), y / (0.31 * PatchM) - drift, z / (0.31 * PatchM));
        // value noise bunches round a half: spread it so the threshold cuts a fair share either way
        h = Math.Clamp(0.5 + 1.8 * (h - 0.5), 0.0, 1.0);
        foreach (var (bottom, top) in layers)
            if (altitude > bottom - NearCloudM && altitude < top + NearCloudM) { h += HumidNearCloud; break; }
        return h;
    }

    public static bool Forms(double temperatureK, double humidity, double coldK = ColdK) => temperatureK > 1.0 && temperatureK < coldK && humidity > Threshold;

    /// <summary>
    /// How cold the air has to be for an engine's exhaust to trail, K, by what it burns (the engine's kind,
    /// as in JetModel.Specs). The more water a fuel makes for the heat it gives, the warmer the air its
    /// exhaust still freezes in: kerosene at -40 C, methane (the large turbojet) about 3 degrees warmer,
    /// hydrogen (the dual mode on air) about 10 degrees warmer. (The Schmidt-Appleman criterion; these are
    /// its usual round figures at cruise heights.)
    /// </summary>
    public static double ColdFor(string kind) =>
        kind.StartsWith("bigjet", StringComparison.Ordinal) ? ColdK + 3.0 : kind.StartsWith("combined", StringComparison.Ordinal) ? ColdK + 10.0 : ColdK;
}
