using System;

namespace AdbBluestacks.Esp
{
    public struct Vector3
    {
        public float X, Y, Z;
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static Vector3 Zero { get { return new Vector3(0, 0, 0); } }
        public static Vector3 One { get { return new Vector3(1, 1, 1); } }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vector3 operator *(Vector3 a, float s) { return new Vector3(a.X * s, a.Y * s, a.Z * s); }
        public float Length() { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); }
        public Vector3 Normalized()
        {
            float l = Length();
            if (l < 1e-5f) return Zero;
            return new Vector3(X / l, Y / l, Z / l);
        }
        public bool Sane()
        {
            return !float.IsNaN(X) && !float.IsNaN(Y) && !float.IsNaN(Z)
                && !float.IsInfinity(X) && !float.IsInfinity(Y) && !float.IsInfinity(Z)
                && Math.Abs(X) < 100000 && Math.Abs(Y) < 100000 && Math.Abs(Z) < 100000
                && (X != 0 || Y != 0 || Z != 0);
        }
    }

    public struct Vector4
    {
        public float X, Y, Z, W;
        public Vector4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
    }

    public struct Quat
    {
        public float X, Y, Z, W;
        public Quat(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public static Quat Identity { get { return new Quat(0, 0, 0, 1); } }

        public bool Sane()
        {
            if (float.IsNaN(X) || float.IsNaN(Y) || float.IsNaN(Z) || float.IsNaN(W)) return false;
            if (float.IsInfinity(X) || float.IsInfinity(Y) || float.IsInfinity(Z) || float.IsInfinity(W)) return false;
            float n = X * X + Y * Y + Z * Z + W * W;
            return n > 0.5f && n < 1.5f;
        }

        public static Quat Mul(Quat a, Quat b)
        {
            return new Quat(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);
        }

        public void Normalize()
        {
            float l = (float)Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
            if (l < 1e-5f) { X = 0; Y = 0; Z = 0; W = 1; return; }
            X /= l; Y /= l; Z /= l; W /= l;
        }

        public static Vector3 Rotate(Quat q, Vector3 v)
        {
            float tx = 2f * (q.Y * v.Z - q.Z * v.Y);
            float ty = 2f * (q.Z * v.X - q.X * v.Z);
            float tz = 2f * (q.X * v.Y - q.Y * v.X);
            return new Vector3(
                v.X + q.W * tx + (q.Y * tz - q.Z * ty),
                v.Y + q.W * ty + (q.Z * tx - q.X * tz),
                v.Z + q.W * tz + (q.X * ty - q.Y * tx));
        }

        public Vector3 Forward()
        {
            return new Vector3(2f * (Y * W + Z * X), 2f * (Z * Y - X * W), 1f - 2f * (X * X + Y * Y));
        }

        public Vector3 Up()
        {
            return new Vector3(2f * (Y * X - Z * W), 1f - 2f * (X * X + Z * Z), 2f * (X * W + Y * Z));
        }
    }

    public struct Matrix4x4
    {
        public float M11, M12, M13, M14, M21, M22, M23, M24, M31, M32, M33, M34, M41, M42, M43, M44;

        public static Matrix4x4 Mul(Matrix4x4 a, Matrix4x4 b)
        {
            Matrix4x4 m = new Matrix4x4();
            m.M11 = a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31 + a.M14 * b.M41;
            m.M12 = a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32 + a.M14 * b.M42;
            m.M13 = a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33 + a.M14 * b.M43;
            m.M14 = a.M11 * b.M14 + a.M12 * b.M24 + a.M13 * b.M34 + a.M14 * b.M44;
            m.M21 = a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31 + a.M24 * b.M41;
            m.M22 = a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32 + a.M24 * b.M42;
            m.M23 = a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33 + a.M24 * b.M43;
            m.M24 = a.M21 * b.M14 + a.M22 * b.M24 + a.M23 * b.M34 + a.M24 * b.M44;
            m.M31 = a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31 + a.M34 * b.M41;
            m.M32 = a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32 + a.M34 * b.M42;
            m.M33 = a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33 + a.M34 * b.M43;
            m.M34 = a.M31 * b.M14 + a.M32 * b.M24 + a.M33 * b.M34 + a.M34 * b.M44;
            m.M41 = a.M41 * b.M11 + a.M42 * b.M21 + a.M43 * b.M31 + a.M44 * b.M41;
            m.M42 = a.M41 * b.M12 + a.M42 * b.M22 + a.M43 * b.M32 + a.M44 * b.M42;
            m.M43 = a.M41 * b.M13 + a.M42 * b.M23 + a.M43 * b.M33 + a.M44 * b.M43;
            m.M44 = a.M41 * b.M14 + a.M42 * b.M24 + a.M43 * b.M34 + a.M44 * b.M44;
            return m;
        }

        public Vector4 Transform(Vector4 v)
        {
            return new Vector4(
                v.X * M11 + v.Y * M21 + v.Z * M31 + v.W * M41,
                v.X * M12 + v.Y * M22 + v.Z * M32 + v.W * M42,
                v.X * M13 + v.Y * M23 + v.Z * M33 + v.W * M43,
                v.X * M14 + v.Y * M24 + v.Z * M34 + v.W * M44);
        }

        public static Matrix4x4 LookAt(Vector3 eye, Vector3 fwd, Vector3 up)
        {
            Vector3 z = fwd.Normalized();
            if (z.Length() < 0.5f) z = new Vector3(0, 0, 1);
            Vector3 x = Cross(up, z).Normalized();
            if (x.Length() < 0.5f) x = Cross(new Vector3(0, 1, 0), z).Normalized();
            Vector3 y = Cross(z, x);
            Matrix4x4 m = new Matrix4x4();
            m.M11 = x.X; m.M12 = y.X; m.M13 = z.X;
            m.M21 = x.Y; m.M22 = y.Y; m.M23 = z.Y;
            m.M31 = x.Z; m.M32 = y.Z; m.M33 = z.Z;
            m.M41 = -Dot(x, eye); m.M42 = -Dot(y, eye); m.M43 = -Dot(z, eye);
            m.M44 = 1;
            return m;
        }

        public static Matrix4x4 Perspective(float fovDeg, float aspect, float near, float far)
        {
            float h = 1f / (float)Math.Tan(fovDeg * Math.PI / 360.0);
            float w = h / aspect;
            Matrix4x4 m = new Matrix4x4();
            m.M11 = w; m.M22 = h;
            m.M33 = far / (far - near);
            m.M34 = 1f;
            m.M43 = -near * far / (far - near);
            return m;
        }

        public static Vector3 Cross(Vector3 a, Vector3 b)
        {
            return new Vector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }
        public static float Dot(Vector3 a, Vector3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
    }
}