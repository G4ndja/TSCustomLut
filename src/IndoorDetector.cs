using System;
using Bouncyrock.Physics;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace TSCustomLut
{
    /// <summary>
    /// Ultra-lightweight roof/ceiling detector for TaleSpire interiors.
    /// Casts 5 upward rays at 10 Hz (< 0.005 ms CPU, 0 GC allocs) against TileHidden + Tile layers.
    /// Counts a probe as indoors only if the overhead roof is cut-away (TileHidden) OR the physical
    /// camera itself is underneath the visible ceiling (prevents outdoor false positives when looking
    /// down at an uncut tavern roof from above).
    /// </summary>
    internal sealed class IndoorDetector
    {
        private const float SampleInterval = 0.10f;
        private const float BoundsInterval = 0.75f;
        private const float ProbeRadius = 1.8f;
        private const float MinCeilingClearance = 0.75f;
        private const float SmoothSpeed = 4.5f;

        private readonly CollisionFilter _hiddenRoofFilter = BouncePhysicsLayers.GetQueryFilterByLayerNames("TileHidden");
        private readonly CollisionFilter _visibleRoofFilter = BouncePhysicsLayers.GetQueryFilterByLayerNames("Tile");
        private readonly float2[] _offsets =
        {
            new float2(0f, 0f),
            new float2(ProbeRadius, 0f),
            new float2(-ProbeRadius, 0f),
            new float2(0f, ProbeRadius),
            new float2(0f, -ProbeRadius)
        };
        private readonly float[] _weights = { 2f, 1f, 1f, 1f, 1f };

        private Aabb _bounds;
        private bool _hasBounds;
        private float _nextBoundsRefresh;
        private float _nextSampleTime;
        private float _targetIndoor;
        private float _smoothedIndoor;

        public float IndoorFactor => _smoothedIndoor;

        public void Reset()
        {
            _hasBounds = false;
            _nextBoundsRefresh = 0f;
            _nextSampleTime = 0f;
            _targetIndoor = 0f;
            _smoothedIndoor = 0f;
        }

        public float Update(bool enabled)
        {
            if (!enabled)
            {
                _targetIndoor = 0f;
                _smoothedIndoor = 0f;
                return 0f;
            }

            if (!BoardSessionManager.HasInstance || !BoardSessionManager.InBoard || !CameraController.HasInstance)
            {
                _targetIndoor = 0f;
                _smoothedIndoor = 0f;
                return 0f;
            }

            float now = Time.unscaledTime;
            if (now >= _nextSampleTime)
            {
                _nextSampleTime = now + SampleInterval;
                _targetIndoor = SampleIndoorCoverage(now);
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.25f);
            float alpha = 1f - Mathf.Exp(-dt * SmoothSpeed);
            _smoothedIndoor = Mathf.Lerp(_smoothedIndoor, _targetIndoor, alpha);
            if (_smoothedIndoor < 0.002f) _smoothedIndoor = 0f;
            return _smoothedIndoor;
        }

        private float SampleIndoorCoverage(float now)
        {
            if (!PhysicsEngine.TryGetDefaultEngine(out PhysicsEngine engine) || !engine.PhysicsWorld.IsCreated)
                return 0f;

            if (!_hasBounds || now >= _nextBoundsRefresh)
            {
                _bounds = engine.PhysicsWorld.CollisionWorld.CalculateAabb();
                _nextBoundsRefresh = now + BoundsInterval;
                _hasBounds = true;
            }

            if (_bounds.Max.y < _bounds.Min.y)
                return 0f;

            Vector3 focus = CameraController.Position;
            float3 camPos = CameraController.CameraPosition;
            float planeY = CameraController.CameraPlaneHeight;
            float probeY = Mathf.Max(planeY, _bounds.Min.y) + 0.55f;
            float ceilingTop = _bounds.Max.y + 1.5f;
            float maxDist = ceilingTop - probeY;
            if (maxDist <= MinCeilingClearance)
                return 0f;

            var up = new float3(0f, 1f, 0f);
            float covered = 0f;
            float totalWeight = 0f;

            for (int i = 0; i < _offsets.Length; i++)
            {
                float x = focus.x + _offsets[i].x;
                float z = focus.z + _offsets[i].y;
                float w = _weights[i];
                totalWeight += w;

                if (x < _bounds.Min.x || x > _bounds.Max.x || z < _bounds.Min.z || z > _bounds.Max.z)
                    continue;

                var origin = new float3(x, probeY, z);

                // 1. Roof cut away via HideHeightPlane / CutVolume -> player is explicitly peering inside
                if (engine.Raycast(origin, up, out HitInfo hiddenHit, maxDist, _hiddenRoofFilter) &&
                    hiddenHit.point.y >= probeY + MinCeilingClearance)
                {
                    covered += w;
                    continue;
                }

                // 2. Uncut ceiling/cave roof -> only counts as indoors if the physical camera is under that ceiling
                if (engine.Raycast(origin, up, out HitInfo visHit, maxDist, _visibleRoofFilter) &&
                    visHit.point.y >= probeY + MinCeilingClearance &&
                    camPos.y < visHit.point.y + 0.5f)
                {
                    covered += w;
                }
            }

            float rawRatio = totalWeight > 0f ? Mathf.Clamp01(covered / totalWeight) : 0f;
            return Mathf.SmoothStep(0.18f, 0.68f, rawRatio);
        }
    }
}
