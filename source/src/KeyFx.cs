using System;
using UnityEngine;

namespace MwcSorbetKey
{
    /// <summary>Моргание «аварийкой» вокруг машины при поиске/запуске/остановке.</summary>
    public class HazardFx
    {
        Transform car;
        GameObject root;
        GameObject[] lamps;
        Light glow;
        Material mat;
        float startTime = -1f;
        float duration;
        float onTime = 0.15f;
        float offTime = 0.115f;

        public void Flash(Transform targetCar, int count)
        {
            if (targetCar == null || count <= 0) return;
            Ensure(targetCar);
            if (root == null) return;
            duration = count * (onTime + offTime);
            startTime = Time.time;
            root.SetActive(true);
            Apply(true);
        }

        public void Tick()
        {
            if (startTime < 0f) return;
            float t = Time.time - startTime;
            if (t >= duration)
            {
                startTime = -1f;
                Apply(false);
                if (root != null) root.SetActive(false);
                return;
            }
            bool lit = Mathf.Repeat(t, onTime + offTime) < onTime;
            Apply(lit);
        }

        void Apply(bool lit)
        {
            if (lamps != null)
            {
                for (int i = 0; i < lamps.Length; i++)
                    if (lamps[i] != null) lamps[i].SetActive(lit);
            }
            if (glow != null) glow.enabled = lit;
        }

        void Ensure(Transform targetCar)
        {
            if (root != null && car == targetCar) return;
            if (root != null) UnityEngine.Object.Destroy(root);
            car = targetCar;
            root = new GameObject("MwcSorbetKey_Hazards");
            root.layer = 2;
            root.transform.parent = targetCar;
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;

            Shader sh = Shader.Find("Unlit/Color");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Diffuse");
            mat = new Material(sh);
            Color col = new Color(1f, 0.52f, 0.06f, 1f);
            mat.color = col;
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);

            // углы кузова в локальных координатах машины: для Sorbet — выверенные позиции,
            // для Corris Rivett (и других) — по габаритам рендереров, чтобы огни попали на кузов
            Vector3[] pos;
            Vector3 glowLocal = new Vector3(0f, 0.45f, -1.7f);
            if (targetCar.name.ToUpperInvariant().Contains("CORRIS") && TryLocalBounds(targetCar, out localBounds))
            {
                Vector3 c = localBounds.center;
                Vector3 e = localBounds.extents;
                float lx = e.x * 0.86f;
                float fy = c.y + e.y * 0.05f;
                float ry = c.y + e.y * 0.12f;
                float fz = c.z + e.z * 0.92f;
                float rz = c.z - e.z * 0.92f;
                pos = new Vector3[]
                {
                    new Vector3(c.x - lx, fy, fz),
                    new Vector3(c.x + lx, fy, fz),
                    new Vector3(c.x - lx, ry, rz),
                    new Vector3(c.x + lx, ry, rz)
                };
                glowLocal = new Vector3(c.x, ry + 0.15f, c.z - e.z * 0.7f);
            }
            else
            {
                pos = new Vector3[]
                {
                    new Vector3(-0.69f, 0.28f, 1.88f),
                    new Vector3( 0.69f, 0.28f, 1.88f),
                    new Vector3(-0.63f, 0.34f, -2.20f),
                    new Vector3( 0.63f, 0.34f, -2.20f)
                };
            }
            lamps = new GameObject[pos.Length];
            for (int i = 0; i < pos.Length; i++)
            {
                GameObject lamp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                lamp.name = "HazardLamp" + i;
                lamp.layer = 2;
                Collider c = lamp.GetComponent<Collider>();
                if (c != null) { c.enabled = false; UnityEngine.Object.Destroy(c); }
                lamp.transform.parent = root.transform;
                lamp.transform.localPosition = pos[i];
                lamp.transform.localRotation = Quaternion.identity;
                lamp.transform.localScale = new Vector3(0.13f, 0.085f, 0.075f);
                MeshRenderer mr = lamp.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                lamps[i] = lamp;
            }

            GameObject gl = new GameObject("HazardGlow");
            gl.transform.parent = root.transform;
            gl.transform.localPosition = glowLocal;
            glow = gl.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.55f, 0.12f);
            glow.intensity = 2.0f;
            glow.range = 6.5f;
            glow.shadows = LightShadows.None;
            glow.enabled = false;

            root.SetActive(false);
        }

        Bounds localBounds;

        /// <summary>Габариты кузова в локальных координатах машины (по включённым рендерерам).</summary>
        static bool TryLocalBounds(Transform car, out Bounds lb)
        {
            lb = new Bounds();
            bool has = false;
            Renderer[] rs;
            try { rs = car.GetComponentsInChildren<Renderer>(false); }
            catch { return false; }
            if (rs == null) return false;
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null || !r.enabled) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                Bounds b = r.bounds;
                if (b.size.x <= 0.01f && b.size.y <= 0.01f && b.size.z <= 0.01f) continue;
                Vector3 mn = b.min, mx = b.max;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 w = new Vector3((k & 1) == 0 ? mn.x : mx.x, (k & 2) == 0 ? mn.y : mx.y, (k & 4) == 0 ? mn.z : mx.z);
                    Vector3 l = car.InverseTransformPoint(w);
                    if (!has) { lb = new Bounds(l, Vector3.zero); has = true; }
                    else lb.Encapsulate(l);
                }
            }
            return has && lb.size.x > 0.5f && lb.size.z > 1.0f && lb.size.z < 12f && lb.size.x < 5f;
        }
    }
}
