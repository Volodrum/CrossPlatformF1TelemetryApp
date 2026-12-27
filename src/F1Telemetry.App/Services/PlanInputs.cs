using F1Telemetry.Core.Energy;

namespace F1Telemetry.App.Services;

/// <summary>What the planner is given: the car model and the lap each kind of plan is built on.</summary>
/// <param name="Race">The typical lap (the sessions' typical laps averaged): a race plan must hold for every one of them.</param>
/// <param name="RaceLaps">How many typical laps <paramref name="Race"/> averages.</param>
/// <param name="Qualifying">The fastest lap of the sessions: one push lap.</param>
/// <param name="IsDriven">They are the laps of the session being driven: the ticked ones have too few.</param>
public sealed record PlanInputs(ErsCarModel Model, LapProfile Race, int RaceLaps, string RaceBasis, LapProfile Qualifying, string QualifyingBasis, bool IsDriven = false);
