namespace Astrolabe.Course;

/// <summary>
/// The rules of steps that gather their own ingredients (<see cref="Funding.Self"/>), on plain numbers:
/// <see cref="Queue"/> asks when to gather.
/// </summary>
static class Ingredients
{
    /// <summary>
    /// The step needs more of an ingredient: too few for the next action to start, counting only what is above
    /// <paramref name="keep"/>. A running action goes on until nothing is left, as a Herblore batch uses its herbs one
    /// bottle at a time and stopping it throws the brewing away.
    /// </summary>
    /// <param name="start">What one action needs in the bank to start.</param>
    public static bool Short(int have, int keep, int start, bool running) => have - keep < (running ? 1 : start);
}
