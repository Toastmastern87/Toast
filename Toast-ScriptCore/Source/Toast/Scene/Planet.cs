using System.Linq;

namespace Toast
{
    public static class Planet
    {
        public static Vector3 Translation
        {
            get
            {
                InternalCalls.Planet_GetTranslation(out Vector3 result);
                return result;
            }

            set
            {
                InternalCalls.Planet_SetTranslation(ref value);
            }
        }

        public static double Gravity
        {
            get
            {
                return InternalCalls.Planet_GetGravity();
            }

            set
            {
                ;// TO DO
            }
        }

        public static double Radius
        {
            get
            {
                return InternalCalls.Planet_GetRadius();
            }
        }

        public static double GravitationalParameter
        {
            get 
            {
                return Gravity * Radius * Radius;
            }
        }

        public static double GetPeriapsisRadius(Vector3 position, Vector3 velocity)
        {
            Vector3 center = Translation;
            double mu = GravitationalParameter;
            double rx = (double)position.X - center.X, ry = (double)position.Y - center.Y, rz = (double)position.Z - center.Z;
            double vx = velocity.X, vy = velocity.Y, vz = velocity.Z;

            double r = System.Math.Sqrt(rx * rx + ry * ry + rz * rz);
            double vSq = vx * vx + vy * vy + vz * vz;
            double energy = 0.5 * vSq - mu / r;

            double hx = ry * vz - rz * vy;
            double hy = rz * vx - rx * vz;
            double hz = rx * vy - ry * vx;
            double hSq = hx * hx + hy * hy + hz * hz;

            double e = System.Math.Sqrt(System.Math.Max(0.0, 1.0 + 2.0 * energy * hSq / (mu * mu)));
            return hSq / (mu * (1.0 + e));
        }

        public static double GetPeriapsisAltitude(Vector3 position, Vector3 velocity)
        {
            return GetPeriapsisRadius(position, velocity) - Radius;
        }
    }
}
