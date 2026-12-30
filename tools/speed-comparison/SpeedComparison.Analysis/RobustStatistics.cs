namespace SpeedComparison.Analysis;

public static class RobustStatistics
{
    private const double NormalConsistencyConstant = 1.4826;

    public static double Median(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            throw new ArgumentException("The median of an empty sample is undefined.", nameof(values));
        }

        var sorted = values.ToArray();
        Array.Sort(sorted);
        return sorted.Length % 2 == 0
            ? (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2
            : sorted[sorted.Length / 2];
    }

    public static double MedianAbsoluteDeviation(IReadOnlyList<double> values)
    {
        var median = Median(values);
        var deviations = new double[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            deviations[index] = Math.Abs(values[index] - median);
        }

        return Median(deviations);
    }

    public static double RobustStandardDeviation(IReadOnlyList<double> values)
        => NormalConsistencyConstant * MedianAbsoluteDeviation(values);

    // The metric is a ratio, and an arithmetic mean would let the slowest reference dominate it.
    public static double GeometricMean(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            throw new ArgumentException("The geometric mean of an empty sample is undefined.", nameof(values));
        }

        var logarithmSum = 0.0;
        foreach (var value in values)
        {
            if (value <= 0)
            {
                throw new ArgumentException("The geometric mean requires strictly positive values.", nameof(values));
            }

            logarithmSum += Math.Log(value);
        }

        return Math.Exp(logarithmSum / values.Count);
    }

    public static double UpperTailProbability(IReadOnlyList<double> candidate, IReadOnlyList<double> baseline)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(baseline);
        if (candidate.Count == 0 || baseline.Count == 0)
        {
            return 1.0;
        }

        var combined = new (double Value, bool IsCandidate)[candidate.Count + baseline.Count];
        for (var index = 0; index < candidate.Count; index++)
        {
            combined[index] = (candidate[index], true);
        }

        for (var index = 0; index < baseline.Count; index++)
        {
            combined[candidate.Count + index] = (baseline[index], false);
        }

        Array.Sort(combined, static (left, right) => left.Value.CompareTo(right.Value));

        var candidateRankSum = 0.0;
        var tieCorrection = 0.0;
        var position = 0;
        while (position < combined.Length)
        {
            var last = position;
            while (last + 1 < combined.Length && combined[last + 1].Value.Equals(combined[position].Value))
            {
                last++;
            }

            var averageRank = (position + last) / 2.0 + 1.0;
            for (var index = position; index <= last; index++)
            {
                if (combined[index].IsCandidate)
                {
                    candidateRankSum += averageRank;
                }
            }

            double tiedCount = last - position + 1;
            if (tiedCount > 1)
            {
                tieCorrection += (tiedCount * tiedCount * tiedCount) - tiedCount;
            }

            position = last + 1;
        }

        double candidateCount = candidate.Count;
        double baselineCount = baseline.Count;
        var total = candidateCount + baselineCount;
        var u = candidateRankSum - (candidateCount * (candidateCount + 1) / 2.0);
        var mean = candidateCount * baselineCount / 2.0;
        var variance = candidateCount * baselineCount / 12.0
            * (total + 1.0 - (tieCorrection / (total * (total - 1.0))));
        if (variance <= 0)
        {
            return 1.0;
        }

        // The continuity correction keeps the discrete U statistic from overstating significance.
        var z = (u - mean - 0.5) / Math.Sqrt(variance);
        return 1.0 - NormalCumulativeDistribution(z);
    }

    public static double NormalCumulativeDistribution(double z)
        => 0.5 * ComplementaryError(-z / Math.Sqrt(2));

    // Chebyshev approximation of erfc with a fractional error below 1.2e-7. It avoids a numerics dependency.
    private static double ComplementaryError(double x)
    {
        var t = 1.0 / (1.0 + (0.5 * Math.Abs(x)));

        var polynomial = -0.82215223 + (t * 0.17087277);
        polynomial = 1.48851587 + (t * polynomial);
        polynomial = -1.13520398 + (t * polynomial);
        polynomial = 0.27886807 + (t * polynomial);
        polynomial = -0.18628806 + (t * polynomial);
        polynomial = 0.09678418 + (t * polynomial);
        polynomial = 0.37409196 + (t * polynomial);
        polynomial = 1.00002368 + (t * polynomial);
        polynomial = -1.26551223 + (t * polynomial);

        var series = t * Math.Exp((-x * x) + polynomial);
        return x >= 0 ? series : 2.0 - series;
    }
}
