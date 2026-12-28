// Samples that a live capture saw but did not add to the stacks.
sealed record AttachInfo(long InactiveSamples, long EmptySamples);
