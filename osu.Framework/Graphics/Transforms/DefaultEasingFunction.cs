// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace osu.Framework.Graphics.Transforms
{
    /// <summary>
    /// An easing function corresponding to one of the <see cref="Easing"/> types.
    /// </summary>
    public readonly struct DefaultEasingFunction : IEasingFunction
    {
        private const double half_pi = Math.PI * 0.5;
        private const double elastic_const = 2 * Math.PI / .3;
        private const double elastic_const2 = .3 / 4;
        private const double in_out_elastic_const = elastic_const / 1.5;
        private const double in_out_elastic_const2 = elastic_const2 * 1.5;

        private const double back_const = 1.70158;
        private const double back_const2 = back_const * 1.525;

        private const double bounce_const = 1 / 2.75;

        // constants used to fix expo and elastic curves to start/end at 0/1
        private static readonly double expo_offset = double.Exp2(-10);
        private static readonly double elastic_offset_full = double.Exp2(-11);
        private static readonly double elastic_offset_half = double.Exp2(-10) * Math.Sin((.5 - elastic_const2) * elastic_const);
        private static readonly double elastic_offset_quarter = double.Exp2(-10) * Math.Sin((.25 - elastic_const2) * elastic_const);
        private static readonly double in_out_elastic_offset = double.Exp2(-10) * Math.Sin((1 - in_out_elastic_const2) * in_out_elastic_const);

        private readonly Easing easing;

        /// <summary>
        /// Creates a new <see cref="DefaultEasingFunction"/> for an <see cref="Easing"/>.
        /// </summary>
        /// <param name="easing">The <see cref="Easing"/> type.</param>
        public DefaultEasingFunction(Easing easing)
        {
            this.easing = easing;
        }

        public double ApplyEasing(double time)
        {
            switch (easing)
            {
                default:
                    return time;

                case Easing.In:
                case Easing.InQuad:
                    return time * time;

                case Easing.Out:
                case Easing.OutQuad:
                    return time * (2 - time);

                case Easing.InOutQuad:
                    if (time < .5) return time * time * 2;

                    return --time * time * -2 + 1;

                case Easing.InCubic:
                    return time * time * time;

                case Easing.OutCubic:
                    return --time * time * time + 1;

                case Easing.InOutCubic:
                    if (time < .5) return time * time * time * 4;

                    return --time * time * time * 4 + 1;

                case Easing.InQuart:
                {
                    double t2 = time * time;
                    return t2 * t2;
                }

                case Easing.OutQuart:
                {
                    double t = time - 1;
                    double t2 = t * t;
                    return 1 - t2 * t2;
                }

                case Easing.InOutQuart:
                {
                    if (time < .5)
                    {
                        double t2 = time * time;
                        return t2 * t2 * 8;
                    }

                    double t = time - 1;
                    double tm2 = t * t;
                    return tm2 * tm2 * -8 + 1;
                }

                case Easing.InQuint:
                {
                    double t2 = time * time;
                    return t2 * t2 * time;
                }

                case Easing.OutQuint:
                {
                    double t = time - 1;
                    double t2 = t * t;
                    return t2 * t2 * t + 1;
                }

                case Easing.InOutQuint:
                {
                    if (time < .5)
                    {
                        double t2 = time * time;
                        return t2 * t2 * time * 16;
                    }

                    double t = time - 1;
                    double tm2 = t * t;
                    return tm2 * tm2 * t * 16 + 1;
                }

                case Easing.InSine:
                    return 1 - Math.Cos(time * half_pi);

                case Easing.OutSine:
                    return Math.Sin(time * half_pi);

                case Easing.InOutSine:
                    return .5 - .5 * Math.Cos(Math.PI * time);

                case Easing.InExpo:
                    return double.Exp2(10 * (time - 1)) + expo_offset * (time - 1);

                case Easing.OutExpo:
                    return -double.Exp2(-10 * time) + 1 + expo_offset * time;

                case Easing.InOutExpo:
                    if (time < .5) return .5 * (double.Exp2(20 * time - 10) + expo_offset * (2 * time - 1));

                    return 1 - .5 * (double.Exp2(-20 * time + 10) + expo_offset * (-2 * time + 1));

                case Easing.InCirc:
                    return 1 - Math.Sqrt(1 - time * time);

                case Easing.OutCirc:
                    return Math.Sqrt(1 - --time * time);

                case Easing.InOutCirc:
                    if ((time *= 2) < 1) return .5 - .5 * Math.Sqrt(1 - time * time);

                    return .5 * Math.Sqrt(1 - (time -= 2) * time) + .5;

                case Easing.InElastic:
                    return -double.Exp2(-10 + 10 * time) * Math.Sin((1 - elastic_const2 - time) * elastic_const) + elastic_offset_full * (1 - time);

                case Easing.OutElastic:
                    return double.Exp2(-10 * time) * Math.Sin((time - elastic_const2) * elastic_const) + 1 - elastic_offset_full * time;

                case Easing.OutElasticHalf:
                    return double.Exp2(-10 * time) * Math.Sin((.5 * time - elastic_const2) * elastic_const) + 1 - elastic_offset_half * time;

                case Easing.OutElasticQuarter:
                    return double.Exp2(-10 * time) * Math.Sin((.25 * time - elastic_const2) * elastic_const) + 1 - elastic_offset_quarter * time;

                case Easing.InOutElastic:
                    if ((time *= 2) < 1)
                    {
                        return -.5 * (double.Exp2(-10 + 10 * time) * Math.Sin((1 - in_out_elastic_const2 - time) * in_out_elastic_const)
                                      - in_out_elastic_offset * (1 - time));
                    }

                    return .5 * (double.Exp2(-10 * --time) * Math.Sin((time - in_out_elastic_const2) * in_out_elastic_const)
                                 - in_out_elastic_offset * time) + 1;

                case Easing.InBack:
                    return time * time * ((back_const + 1) * time - back_const);

                case Easing.OutBack:
                    return --time * time * ((back_const + 1) * time + back_const) + 1;

                case Easing.InOutBack:
                    if ((time *= 2) < 1) return .5 * time * time * ((back_const2 + 1) * time - back_const2);

                    return .5 * ((time -= 2) * time * ((back_const2 + 1) * time + back_const2) + 2);

                case Easing.InBounce:
                    return 1 - outBounce(1 - time);

                case Easing.OutBounce:
                    return outBounce(time);

                case Easing.InOutBounce:
                    if (time < .5) return .5 - .5 * outBounce(1 - time * 2);

                    return outBounce((time - .5) * 2) * .5 + .5;

                case Easing.OutPow10:
                {
                    double t = time - 1;
                    double t2 = t * t;
                    double t4 = t2 * t2;
                    double t8 = t4 * t4;
                    return t8 * t2 * t + 1;
                }
            }
        }

        private static double outBounce(double time)
        {
            if (time < bounce_const)
                return 7.5625 * time * time;
            if (time < 2 * bounce_const)
                return 7.5625 * (time -= 1.5 * bounce_const) * time + .75;
            if (time < 2.5 * bounce_const)
                return 7.5625 * (time -= 2.25 * bounce_const) * time + .9375;

            return 7.5625 * (time -= 2.625 * bounce_const) * time + .984375;
        }
    }
}
