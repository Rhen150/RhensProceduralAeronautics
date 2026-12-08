namespace ProcAeroParts.Physics;

/// <summary>
/// The angle-of-attack limiter: holds the pitch stick so that no strip of the craft's main wing passes a set
/// share of its stall angle. The same class, on the yaw stick, holds the sideslip (WingFlight.Flight.Slip).
///
/// Why (Rhen, 2026-12-05): "the wings seem to cause a spontaneous roll, likely due to stall characteristics",
/// and then "make fixes and test until the problem is gone". The flights of that day (docs/OPEN_ISSUES.md,
/// issue 1) showed every such roll starting the moment the wing passed its stall angle: past it a wing going
/// down in a roll loses lift, and the roll feeds itself (autorotation). Nothing kept a craft below that angle.
/// A pitch key is a full stick; the G limiter holds g, and below corner speed the wing stalls before the g is
/// reached; the stability assist's RATE law holds the attitude while the speed bleeds off, and so raises the
/// angle of attack by itself until the wing stalls.
///
/// The measure is the "share": a strip's angle of attack from its zero-lift angle, over the angle at which it
/// stalls (WingLift.At's `effective` over WingLift.StallAngle, where the lift peaks). 1 is the stall. The
/// caller gives the highest share among the main wing's strips, signed toward the craft's top (Up), and the
/// lowest (Down, negative with the wing loaded from above). Both are the strips' own figures wherever they
/// stand: Down is above nothing while every strip is loaded from below, and it has to be, so that its rate
/// shows a push coming before the wing is loaded the other way. For the sideslip the share is the sideslip
/// angle over a set angle, and Up and Down are both that one figure.
///
/// The working:
///
///   - What a full stick adds is worked out from the craft (PerStick: the angle of attack at which the wings'
///     restoring moment meets the pitch surfaces', over the stall angle), and how fast the craft swings about
///     this axis when let go (Swing, from the same restoring moment and the craft's inertia).
///   - From those two the limiter keeps a model of what the stick has done so far (Model): the stick as it was
///     let through, slowed as the surfaces are (Slew) and then as a craft of that swing answers. The share
///     less the model's is what is not the stick's doing: where the craft balances with the stick centred,
///     its trim, the speed going, a gust, a roll turning sideslip into angle of attack.
///   - The stick is let go as far as: the room from that balance to the limit, less what is still on its way
///     (the share's rate over a lead time), over PerStick. So a full pull is cut at once to what is worth the
///     limit, before the nose has moved; a stick thrown from stop to stop is cut the same, because the model
///     lags as the craft does; and a balance that moves from outside is followed as it moves. With the share
///     steady at the limit the answer is the stick as it stands.
///   - The lead is at least Lead, and at least 1.2 over the swing: a craft that swings slowly answers slowly
///     and has to be seen coming from further off.
///   - Unlike the G limiter it may push (Push): a craft that slows with its nose held up, or one that balances
///     past its stall with the stick centred, has to have its nose put down. A stall is not a load the pilot
///     chose. A cut counts only the share's coming on, never its going back, so it does not open up because
///     the nose happens to be swinging away; a push past the centre goes by where the share is really heading,
///     and lets go as soon as the share is on its way back.
///   - Trim: a craft that goes past the limit all the same is taken to be that much livelier than its wings
///     say. Only up to twice, only from a small overshoot (a wing far past its stall was not put there by a
///     stick a little too generous: the first try learned 3.9 from a craft thrown into a spin by its rudder),
///     and it eases back while nothing is being cut.
///
/// What came before, all flown on 2026-12-05 and all in tests/ProcAeroParts.Tests/AlphaGuardTests.cs:
///
///   1. The balance taken as the share now less what the stick of a moment ago (a 0.3 s lag) is worth. A stick
///      thrown from full forward to full back was let through whole while the nose had not yet followed: the
///      Viper swung from 0.9 of its stall one way up to 1.0 the other. A craft a third livelier than its wings
///      say hunted.
///   2. The same, but the balance kept as last known while the share moved fast with the stick moving. That
///      held the reversals. But a balance that really did move from outside, while the stick moved too, went
///      stale. After a roll had carried the Viper's nose 14 degrees out and back, the sideslip limiter went on
///      pushing rudder against a sideslip that was no longer there, and threw the nose 28 degrees out the other
///      side. Mended for that case, it still did the like on the Blackbird: full rudder against 10 degrees of
///      sideslip, and then nothing while the nose swung through and 18 degrees out the other side.
///   3. Fixed times throughout, tuned on the Viper's pitch at 150 m/s (about 4 radians a second). Its yaw at
///      65 m/s swings at 1.2, and the sideslip went to 33 degrees with full opposite rudder already asked.
///
/// The model replaces the remembering in 1 and 2: it is in step with the craft by construction, so nothing
/// has to be frozen and nothing goes stale.
/// </summary>
public sealed class AlphaGuard
{
    /// <summary>The share of the stall angle held to, the least seconds of the share's rate counted as already here, and how far the limiter may push the stick the other way (0 to 1). Set by the bridge's `alphalimit` for tuning.</summary>
    public static double Most = 0.88, Lead = 0.4, Push = 1.0;
    /// <summary>This limiter's own share to hold to, in place of Most (the sideslip limiter's).</summary>
    public double? Hold;

    /// <summary>Each step, from the caller: the highest and the lowest share among the main wing's strips, and the shares a full stick adds.</summary>
    public double Up, Down, PerStick;
    /// <summary>From the caller: the craft's swing about this axis, radians a second (0 for not known), and how fast its surfaces cross their travel, travels a second.</summary>
    public double Swing, Slew = 2.4;
    /// <summary>Kept: the shares' rates and last values, and how much livelier than worked out the craft has shown itself.</summary>
    public double RateUp, RateDown, PrevUp, PrevDown, Trim = 1.0;
    /// <summary>Kept, the model: the stick as the surfaces have followed it, what a craft of this swing has made of that (in sticks; times PerStick for shares), and its rate.</summary>
    public double ModelStick, Model, ModelRate;
    /// <summary>Handed back: how far the stick may go up and down now (-1 to 1), and whether it was cut at this step (+1 a pull, -1 a push, 0 not).</summary>
    public double Ceiling = 1.0, Floor = -1.0;
    public int Limiting;

    /// <summary>
    /// What a full stick does to the share at once: shares of the stall a second, each second (the pitch acceleration
    /// a full stick gives, over the stall angle). 0: not known, and <see cref="Limit"/> is as it was before 2026-12-06.
    /// <para>Why it is here. Rhen, 2026-12-06, SimplePassenger_016 in RATE: "i just pulled up off the runway and
    /// everything was good, then i tried to pull up a bit more and the elevators clearly didn't listen and i nosedived."
    /// His flight left no recording. The same take-off flown through the bridge (logs,
    /// procaeroparts_flight_takeoff_5.csv: a pull held from 63 m/s) did this: the whole elevator on the runway rotated
    /// the craft at 21 degrees a second, it left the ground at 7.9 degrees of angle of attack (it stalls at 5.9) and
    /// went on to 15.6, a wing dropped to 32 degrees of bank, the limiter pushed the nose down at 13 degrees a second,
    /// and then, with the wing at 0.2 to 0.45 of its stall, 14 m up and the pull key still held, it let 0.06 to 0.15
    /// of the stick through for two and a half seconds. A wing tip met the runway.</para>
    /// <para>The limit of 0.1 came from <see cref="PerStick"/>: this craft's elevator is far stronger than the craft
    /// is stable, so a full stick held for ever is worth eight stall angles (the cap), and the limiter lets through
    /// only the stick whose settled share is under the limit. That is the right stick to hold near the stall. It is
    /// the wrong one far under it, where the craft would take seconds to get there and the pilot needs the nose up
    /// now. So, with the share <see cref="OpenLead"/> ahead still under the limit (by <see cref="OpenBand"/> if it is rising),
    /// the stick is let through in proportion to what is left: a craft that answers the stick as an acceleration
    /// then closes on that line as a well damped swing of <see cref="OpenPace"/> radians a second, and the settled
    /// limit takes over from there. A craft that answers briskly (a strong restoring moment, a big Power) gets next
    /// to nothing from this and is limited as before.</para>
    /// </summary>
    public double Power;
    /// <summary>
    /// The stick that holds the share where it is: what the stick let through has been while the share stood still
    /// (<see cref="SteadyRate"/>), followed over a second. The line of <see cref="Power"/> is counted from it.
    /// <para>Why. Rhen's own flight after the first form of that line, 2026-12-06 (logs,
    /// procaeroparts_flight_owner_crash_1.csv): "the stall limiter wouldn't let me pull up when my nose was pointed
    /// down, causing a crash. the stall limiter is much too strong and blocking user input when action needs to be
    /// taken is what causes it." SimplePassenger_016 at 66 m/s, 84 m up, the nose 7 degrees down, the pull key held
    /// for seven seconds. The assist asked for 0.23 to 0.33 of the stick; the limiter let 0.11 to 0.15 through, and
    /// this craft needs 0.15 at that speed only to hold its nose. So nothing was let through for the pull at all.
    /// The wing crept from 0.65 to 0.87 of its stall in six seconds and the craft met the ground at 8 m/s. Over the
    /// whole flight 83 % of the time a pull key was down the limiter was cutting it, to half of what was asked, and
    /// in two cuts of five the wing was under 0.7 of its stall.</para>
    /// <para>The line was counted from a centred stick, so on a craft that flies with the stick held back it gave
    /// the trim and no more.</para>
    /// </summary>
    public double Base;
    public static double SteadyRate = 0.05;
    public static double OpenBand = 0.2, OpenLead = 0.4, OpenPace = 3.5, OpenMost = 1.5;
    /// <summary>On the runway (<see cref="Ground"/>): how far ahead the share's rise is counted, and the band under the limit over which a pull is cut from all to nothing.</summary>
    public static double GroundLead = 0.8, GroundBand = 0.15;
    private bool _fresh = true;

    /// <summary>
    /// How many steps old the shares the caller gives are (0 to 3). In the game they are one step old: the wing's
    /// state is read before the physics step that the stick let through acts in. The share is then compared with the
    /// model as it was that many steps ago (a Smith predictor), not with the model now.
    /// <para>Why. Rhen, 2026-12-08, the K20 Harpia: "there is a new oscilation that is showing up in the harpia when
    /// pulling up, it doesnt seem to allow me to pull the gs i want to even though i have plenty of speed and
    /// authority" (logs, procaeroparts_flight_harpia_pull_osc.csv: at 230 m/s the limiter's ceiling flipped between
    /// +0.3 and -0.03 of the stick about twice a second, the angle of attack between 4.4 and 10.7 degrees and the
    /// load between 2 and 8 g). The Harpia's pitch swings at about 10 radians a second. Offline, a craft told the
    /// truth about itself and read one step late hunts from a swing of about 7 radians a second (at 72 steps a
    /// second); read at once, it holds at the limit at 14. Until that day the G limiter, at 6 g, cut the pull before
    /// this limiter was reached; with the G limit raised to 18 g the same day, it was this one that held.</para>
    /// </summary>
    public int Seen;
    private readonly double[] _past = new double[4];

    /// <summary>
    /// The model's damping (of critical). Its swing is the caller's, as worked out. In the offline runs a model up to a
    /// quarter faster than the craft still held a stick thrown from stop to stop (0.91 of the stall at worst), and one
    /// slower held that too but was late to push when the balance was thrown from outside as the stick let go.
    /// </summary>
    private const double Damping = 0.5;

    /// <summary>
    /// Nothing held and nothing remembered but Trim: on the ground, too slow, or with the limiter off. `stick` is the
    /// stick as it goes through meanwhile; the model is taken to be settled on it, so that the limiter starts from
    /// where the craft stands.
    ///
    /// <para>`held`: the craft stands on its wheels (or is too slow to fly), so the stick has not moved the wing's
    /// share at all. The surfaces have followed the stick, the craft has not. Without this a pull held on the take-off
    /// roll was taken as a craft already settled on that pull: with a full stick worth 8 stall angles the limiter
    /// reckoned the craft balanced 7.6 stall angles nose-down with the stick centred, and at lift-off it would not let
    /// the stick below +0.86. Rhen's SimplePassenger_012, 2026-12-06 ("it feels like the aircraft doesn't listen to
    /// any of my inputs and almost has a mind of its own"): a pitch key touched for 0.2 s at 104 m/s as the wheels
    /// left, then nothing; the limiter held the nose-up command at 0.8 falling to 0.4 for a second and a half, the
    /// nose rose at 40 degrees a second to 28.7 degrees angle of attack (2.8 times the stall), and the craft rolled
    /// at 70 degrees a second (logs, procaeroparts_roll_20261206_151056.csv).</para>
    /// </summary>
    public void Rest(double stick, bool held = false)
    {
        _fresh = true; RateUp = RateDown = 0.0; ModelStick = stick; Model = held ? 0.0 : stick; ModelRate = 0.0; Ceiling = 1.0; Floor = -1.0; Limiting = 0;
        Base = held ? 0.0 : stick;
        Array.Fill(_past, Model);
    }

    /// <summary>The stick as the limiter lets it through, -1 to 1 (nose up +).</summary>
    /// <summary>
    /// A pull on the take-off roll (wheels on the ground, fast enough for the surfaces to matter). The limiter proper
    /// is off there, because its model of what the stick has done means nothing on wheels (<see cref="Rest"/>). But a
    /// whole elevator held on the runway rotates the craft straight through its stall before the wheels have left
    /// (<see cref="Power"/> has the flight). So a pull is cut by what is measured alone: all of it while the share,
    /// and its rise <see cref="GroundLead"/> ahead, are <see cref="GroundBand"/> under the limit, none of it at the
    /// limit, and past it the nose is pushed down. That makes the rotation slow down as the nose comes up. A push is
    /// let through whole.
    /// </summary>
    public double Ground(double stick, double dt)
    {
        double step = Math.Clamp(dt, 1e-3, 0.1), most = Hold ?? Most;
        if (_fresh) { _fresh = false; PrevUp = Up; PrevDown = Down; RateUp = RateDown = 0.0; }
        double ease = Math.Min(1.0, step / 0.1);
        RateUp += ((Up - PrevUp) / step - RateUp) * ease;
        RateDown += ((Down - PrevDown) / step - RateDown) * ease;
        PrevUp = Up; PrevDown = Down;
        // Below nothing it is a push: this craft went on rotating at 6 degrees a second on its main wheels with the
        // stick centred (the wing ahead of the wheels lifts the nose more the higher it is).
        double gate = Math.Clamp((most - Up - Math.Max(RateUp, 0.0) * GroundLead) / Math.Max(GroundBand, 0.01), -Math.Clamp(Push, 0.0, 1.0), 1.0);
        double let = Math.Min(stick, gate);
        // the model as Rest(held) leaves it: the surfaces have followed the stick, the craft has not
        ModelStick = let; Model = 0.0; ModelRate = 0.0; Ceiling = gate; Floor = -1.0; Limiting = let < stick - 1e-4 ? 1 : 0; Array.Fill(_past, 0.0);
        Base = 0.0;
        return let;
    }

    public double Limit(double stick, double dt)
    {
        double step = Math.Clamp(dt, 1e-3, 0.1);
        double per = Math.Max(PerStick * Trim, 0.05), push = Math.Clamp(Push, 0.0, 1.0), most = Hold ?? Most;
        if (_fresh) { _fresh = false; PrevUp = Up; PrevDown = Down; }
        double ease = Math.Min(1.0, step / 0.1);
        RateUp += ((Up - PrevUp) / step - RateUp) * ease;
        RateDown += ((Down - PrevDown) / step - RateDown) * ease;
        PrevUp = Up; PrevDown = Down;
        // the craft's own pace; not known (wings that would not restore it): taken as brisk
        double swing = Swing > 0.0 ? Math.Clamp(Swing, 0.5, 20.0) : 3.0;
        double lead = Math.Max(Lead, 1.2 / swing);
        // what is not the stick's doing: the share less the model's, as it was when the share was read
        int seen = Math.Clamp(Seen, 0, 3);
        double then = seen == 0 ? Model : _past[seen - 1];
        double restUp = Up - per * then, restDown = Down - per * then;
        double Top(double coming) => (most - restUp - coming) / per;
        double Bottom(double coming) => -(most + restDown + coming) / per;
        double top = Top(Math.Max(RateUp, 0.0) * lead), bottom = Bottom(Math.Min(RateDown, 0.0) * lead);
        if (top < 0.0) top = Math.Min(0.0, Top(RateUp * lead));
        if (bottom > 0.0) bottom = Math.Max(0.0, Bottom(RateDown * lead));
        Ceiling = Math.Clamp(top, -push, 1.0);
        Floor = Math.Clamp(bottom, -1.0, push);
        // A push is only ever against a share that is on that side, or will be within the lead. The limits above come
        // from the model of what the stick has done, and a model that is wrong must not fly the craft: the limiter
        // held +0.39 of nose-up stick with every strip at 1.8 to 2.8 times its stall angle the right way up (the same
        // flight, Rest has it). Whatever the model says, a wing loaded from below is not pulled further up by the
        // limiter, and one loaded from above is not pushed further down.
        //
        // And a stick is cut only against a share that is on its side, or will be within the lead. The same flight a
        // second time, put in the air at 110 m/s for the test (SimplePassenger_012 pitches up by itself, hands off, at
        // 65 degrees a second each second): the assist asked for the whole elevator nose-down and the limiter let a
        // third of it through, to keep a wing that stood at 0.7 of its stall the right way up, and rising at three
        // stall angles a second, from stalling the other way up. The model said a third of a stick was already worth
        // that. The wing was past its stall in 0.3 s and the craft tumbled.
        // Far under the limit the stick is let through for what is left, whatever a held stick would settle at (Power).
        if (Power > 0.0)
        {
            double k = Math.Min(OpenMost, OpenPace * OpenPace / Power);
            // One line each side: what is left under the limit, counted OpenLead ahead with the rate as it is, rising
            // or falling. Over the line the stick is let through for what is left. A share still rising keeps
            // OpenBand in hand; one that is falling does not, so a nose going down with the pull held gets the stick
            // back at once (the same take-off, takeoff_8: the push that stopped the rotation was followed by two
            // seconds with nothing let through and the nose 6 degrees lower, the share at 0.5 to 0.9 and falling).
            //
            // Under the line the stick is pushed for what the share is over, not for what a held stick would settle
            // at. The take-off flown with only the runway's limit in (takeoff_6): the craft left the ground at 0.89
            // of its stall, rising at a stall angle a second, and the settled limit asked for 0.07 of the stick
            // nose-down, an eighth of what the share was over (PerStick again). The share went on to 1.39, a wing
            // dropped and the nose fell back at 9 degrees a second with the pull held.
            double lineUp = k * (most - Up - RateUp * OpenLead), lineDown = k * (most + Down + RateDown * OpenLead);
            double openUp = lineUp - k * OpenBand * Math.Clamp(RateUp / 0.2, 0.0, 1.0), openDown = lineDown - k * OpenBand * Math.Clamp(-RateDown / 0.2, 0.0, 1.0);
            // Both counted from the stick that holds the share where it is: Base, or on a craft that restores itself (its
            // swing known, its PerStick under the cap) the model's, if that is further toward the stick. Base is only
            // followed while the share stands still, so a brisk craft brought to the limit straight from a pull found it
            // still at the centred stick of before: the line pushed to nothing at the limit, the share fell, the
            // settled limit let the stick back, and round again, about twice a second (the Harpia, 2026-12-08; Seen).
            bool restores = Swing > 0.0 && PerStick < 7.9;
            double holdUp = restores ? Math.Max(Base, then) : Base, holdDown = restores ? Math.Min(Base, then) : Base;
            if (Base + openUp > Ceiling) Ceiling = Math.Min(1.0, Base + openUp);
            if (Base - openDown < Floor) Floor = Math.Max(-1.0, Base - openDown);
            if (lineUp < 0.0 && holdUp + lineUp < Ceiling) Ceiling = Math.Max(-push, holdUp + lineUp);
            if (lineDown < 0.0 && holdDown - lineDown > Floor) Floor = Math.Min(push, holdDown - lineDown);
        }
        bool below = Down + Math.Min(RateDown, 0.0) * lead > 0.0, above = Up + Math.Max(RateUp, 0.0) * lead < 0.0;
        if (below) Floor = Floor > 0.0 ? 0.0 : -1.0;
        if (above) Ceiling = Ceiling < 0.0 ? 0.0 : 1.0;
        // both at once (a craft tumbling): neither side is given the stick
        if (Floor > Ceiling) Floor = Ceiling = 0.5 * (Floor + Ceiling);
        double let = Math.Clamp(stick, Floor, Ceiling);
        Limiting = let < stick - 1e-4 ? 1 : let > stick + 1e-4 ? -1 : 0;
        double size = Math.Max(Up, -Down);
        if (Limiting != 0 && size > most + 0.03 && size < 1.3 * most / 0.88) Trim = Math.Min(2.0, Trim + 2.0 * (size / most - 1.0) * step);
        else if (Limiting == 0 && Trim > 1.0) Trim = Math.Max(1.0, Trim - 0.02 * step);
        // the model, a step on: the stick through the surfaces' rate, then through a craft of this swing. In short
        // steps, so that a long step of the game's (time warp) does not shake it.
        for (int i = _past.Length - 1; i > 0; i--) _past[i] = _past[i - 1];
        _past[0] = Model;
        int parts = Math.Max(1, (int)Math.Ceiling(step * swing / 0.2));
        double h = step / parts, slew = Math.Max(Slew, 0.2);
        for (int i = 0; i < parts; i++)
        {
            ModelStick += Math.Clamp(let - ModelStick, -slew * h, slew * h);
            ModelRate += (swing * swing * (ModelStick - Model) - 2.0 * Damping * swing * ModelRate) * h;
            Model += ModelRate * h;
        }
        if (Math.Abs(RateUp) < SteadyRate && Math.Abs(RateDown) < SteadyRate) Base = Math.Clamp(Base + (ModelStick - Base) * Math.Min(1.0, step), -1.0, 1.0);
        return let;
    }
}
