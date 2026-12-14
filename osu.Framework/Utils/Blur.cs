// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace osu.Framework.Utils
{
    /// <summary>
    /// Helper methods for blur calculations.
    /// </summary>
    public static class Blur
    {
        /// <summary>
        /// Evaluates a 1-D gaussian distribution with 0 mean and sigma standard deviation at position x.
        /// </summary>
        /// <param name="x">The position to evaluate the distribution at.</param>
        /// <param name="sigma">Standard deviation of the distribution.</param>
        /// <returns>The probability density of the distribution at x.</returns>
        public static double EvalGaussian(float x, float sigma)
        {
            const double inv_sqrt_2_pi = 0.39894;
            return inv_sqrt_2_pi * Math.Exp(-0.5 * x * x / (sigma * sigma)) / sigma;
        }

        /// <summary>
        /// Finds the gaussian blur kernel size where the magnitude of the gaussian distribution within the kernel
        /// is greater than or equal to cutoffThreshold times the maximum of the distribution.
        /// </summary>
        /// <param name="sigma">Standard deviation of the distribution.</param>
        /// <param name="cutoffThreshold">The threshold that defines the kernel size.</param>
        /// <returns>The size of the kernel satisfying the requested threshold.</returns>
        public static int KernelSize(float sigma, float cutoffThreshold = 0.1f)
        {
            if (sigma == 0)
                return 0;

            const int max_radius = 200;

            if (cutoffThreshold <= 0)
                return max_radius;

            if (cutoffThreshold >= 1)
                return 0;

            // Closed-form solution to exp(-0.5 * i^2 / sigma^2) < cutoffThreshold:
            // i > |sigma| * sqrt(-2 * ln(cutoffThreshold)), replacing up to 200 Math.Exp iterations.
            double exactRadius = Math.Abs(sigma) * Math.Sqrt(-2.0 * Math.Log(cutoffThreshold));
            int radius = (int)Math.Min(Math.Floor(exactRadius), max_radius);

            if (radius < max_radius)
            {
                double threshold = cutoffThreshold * EvalGaussian(0, sigma);
                if (radius > 0 && EvalGaussian(radius, sigma) < threshold)
                    radius--;
                else if (EvalGaussian(radius + 1, sigma) >= threshold)
                    radius = Math.Min(radius + 1, max_radius);
            }

            return radius;
        }
    }
}
