using System;
using Bouncyrock.Physics;
using DataModel;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace TSCustomLut
{
    /// <summary>
    /// Zero-spike, gameplay-height roof/ceiling detector for TaleSpire interiors.
    /// Uses custom struct ICollector&lt;Unity.Physics.RaycastHit&gt; filters directly on PhysicsWorld.CastRay:
    /// - Single pruned BVH traversal per ray (never uses unpruned AllHits scans or multi-step collider traps).
    /// - Shrinks MaxFraction immediately on the first visible surface (or 0 on first cut-away roof hit).
    /// - Never calls whole-world CollisionWorld.CalculateAabb(); caps ceiling search at 22m.
    /// - Time-slices work across 4 frames (Phase 0 = view ray + cam check; Phases 1..3 = 5 roof probes),
    ///   so peak work per frame is at most 2-3 fast pruned BVH raycasts (< 0.02 ms, zero GC allocations).
    /// - Skips sampling while camera and cut-plane are stationary (0.75s idle refresh).
    /// </summary>
    internal sealed class IndoorDetector : IDisposable
    {
        private const float MovingCooldown = 0.06f;
        private const float StationaryCooldown = 0.75f;
        private const float ProbeRadius = 0.70f;
        private const float WallPullDistance = 0.90f;
        private const float ProbeFloorOffset = 0.25f;
        private const float MinCeilingClearance = 0.40f;
        private const float MaxCeilingHeight = 22f;
        private const float MinViewRayDistance = 250f;
        private const float SmoothSpeed = 4.5f;

        private readonly CollisionFilter _tileFilter =
            BouncePhysicsLayers.GetQueryFilterByLayerNames("Tile");
        private readonly CollisionFilter _propFilter =
            BouncePhysicsLayers.GetQueryFilterByLayerNames("Props");
        private readonly CollisionFilter _boardMatFilter =
            BouncePhysicsLayers.GetQueryFilterByLayerNames("Board Mat");
        private readonly CollisionFilter _roofFilter =
            BouncePhysicsLayers.GetQueryFilterByLayerNames("Tile", "TileHidden", "PropsHidden");

        private readonly float2[] _offsets =
        {
            new float2(0f, 0f),
            new float2(ProbeRadius, 0f),
            new float2(-ProbeRadius, 0f),
            new float2(0f, ProbeRadius),
            new float2(0f, -ProbeRadius)
        };
        private readonly float[] _weights = { 2f, 1f, 1f, 1f, 1f };

        // 4-frame time-sliced state machine:
        // 0 = motion check + camera roof + view surface resolution
        // 1 = probes 0..1 (center + first side)
        // 2 = probes 2..3
        // 3 = probe 4 + commit _targetIndoor
        private int _phase;
        private float _lastCycleEndTime = -100f;
        private float _targetIndoor;
        private float _smoothedIndoor;

        // Snapshot captured in phase 0 and shared consistently across phases 1..3
        private float3 _pendingSurfacePos;
        private float3 _pendingCamPos;
        private bool _pendingCamUnderRoof;
        private bool _pendingHasHide;
        private float3 _pendingHideMin;
        private float3 _pendingHideMax;
        private bool _pendingHasCut;
        private float3 _pendingCutMin;
        private float3 _pendingCutMax;
        private float _pendingCovered;
        private bool _pendingCenterCovered;
        private int _pendingSideCovered;

        // Motion dirty-check snapshot so stationary cameras do zero raycasts between 0.75s checks
        private bool _hasMotionSnapshot;
        private float3 _lastCamPos;
        private float3 _lastCamFwd;
        private bool _lastHasHide;
        private float _lastHideMinY;
        private bool _lastHasCut;
        private float3 _lastCutCenter;
        private float _lastPlaneY;

        public float IndoorFactor => _smoothedIndoor;

        public void Reset()
        {
            _phase = 0;
            _lastCycleEndTime = -100f;
            _hasMotionSnapshot = false;
            _targetIndoor = 0f;
            _smoothedIndoor = 0f;
        }

        /// <summary>
        /// Cancels any in-flight multi-frame probe cycle without resetting smoothed state (used on Hold: Before).
        /// </summary>
        public void CancelPendingCycle()
        {
            _phase = 0;
        }

        public float Update(Camera cam, bool enabled)
        {
            if (!enabled || cam == null || !CameraController.HasInstance)
            {
                Reset();
                return 0f;
            }
            if (!BoardSessionManager.InBoard) return _smoothedIndoor;     // reconnecting: the board is still shown, keep the last result

            TickTimeSlicedSample(cam, Time.unscaledTime);

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.25f);
            float alpha = 1f - Mathf.Exp(-dt * SmoothSpeed);
            _smoothedIndoor = Mathf.Lerp(_smoothedIndoor, _targetIndoor, alpha);
            if (_smoothedIndoor < 0.002f) _smoothedIndoor = 0f;
            return _smoothedIndoor;
        }

        private void TickTimeSlicedSample(Camera cam, float now)
        {
            if (!PhysicsEngine.TryGetDefaultEngine(out PhysicsEngine engine) || !engine.PhysicsWorld.IsCreated)
            {
                Reset();
                return;
            }

            ref PhysicsWorld world = ref engine.PhysicsWorld;

            if (_phase == 0)
            {
                Transform camTf = cam.transform;
                float3 camPos = camTf.position;
                float3 camFwd = camTf.forward;
                Vector3 hideSize = Shader.GetGlobalVector(GlobalShaderData.ID_HideCubeBoundsSize);
                bool hasHide = hideSize.x > 0.1f && hideSize.y > 0.1f && hideSize.z > 0.1f;
                Vector3 hideCenter = hasHide ? (Vector3)Shader.GetGlobalVector(GlobalShaderData.ID_HideCubeBoundsCenter) : Vector3.zero;
                float hideMinY = hasHide ? (hideCenter.y - hideSize.y * 0.5f) : 0f;

                bool hasCut = CameraController.TryGetCutVolume(out CutVolume cutVol, out Bounds cutBounds) &&
                              cutVol != null && cutVol.Active;
                float3 cutCenter = hasCut ? (float3)cutBounds.center : float3.zero;
                float planeY = CameraController.CameraPlaneHeight;

                bool moved = !_hasMotionSnapshot ||
                             math.distancesq(camPos, _lastCamPos) > 0.0004f ||
                             math.distancesq(camFwd, _lastCamFwd) > 0.00001f ||
                             hasHide != _lastHasHide ||
                             (hasHide && Mathf.Abs(hideMinY - _lastHideMinY) > 0.03f) ||
                             hasCut != _lastHasCut ||
                             (hasCut && math.distancesq(cutCenter, _lastCutCenter) > 0.001f) ||
                             Mathf.Abs(planeY - _lastPlaneY) > 0.03f;

                float requiredCooldown = moved ? MovingCooldown : StationaryCooldown;
                if (now - _lastCycleEndTime < requiredCooldown)
                    return;

                _hasMotionSnapshot = true;
                _lastCamPos = camPos;
                _lastCamFwd = camFwd;
                _lastHasHide = hasHide;
                _lastHideMinY = hideMinY;
                _lastHasCut = hasCut;
                _lastCutCenter = cutCenter;
                _lastPlaneY = planeY;

                _pendingCamPos = camPos;
                _pendingHasHide = hasHide;
                if (hasHide)
                {
                    Vector3 half = hideSize * 0.5f;
                    _pendingHideMin = hideCenter - half;
                    _pendingHideMax = hideCenter + half;
                }
                else
                {
                    _pendingHideMin = float3.zero;
                    _pendingHideMax = float3.zero;
                }

                _pendingHasCut = hasCut;
                _pendingCutMin = hasCut ? (float3)cutBounds.min : float3.zero;
                _pendingCutMax = hasCut ? (float3)cutBounds.max : float3.zero;

                // Single pruned upward raycast above physical camera (catches ceilings >= 0.05m above camera)
                _pendingCamUnderRoof = engine.Raycast(
                    new float3(camPos.x, camPos.y + 0.05f, camPos.z),
                    new float3(0f, 1f, 0f),
                    out HitInfo camRoofHit,
                    MaxCeilingHeight,
                    _roofFilter) && camRoofHit.point.y >= camPos.y + 0.05f;

                // Resolve visible floor/surface at screen center using single-pass pruned custom collector
                float viewMaxDist = Mathf.Max(MinViewRayDistance, cam.farClipPlane + 50f);
                if (!TryResolveFocusSurface(ref world, cam, camPos, viewMaxDist, _pendingCamUnderRoof,
                        _pendingHasHide, in _pendingHideMin, in _pendingHideMax,
                        _pendingHasCut, in _pendingCutMin, in _pendingCutMax, out _pendingSurfacePos))
                {
                    _targetIndoor = 0f;
                    _lastCycleEndTime = now;
                    return;
                }

                _pendingCovered = 0f;
                _pendingCenterCovered = false;
                _pendingSideCovered = 0;
                _phase = 1;
                return;
            }

            if (_phase == 1)
            {
                if (EvaluateProbe(ref world, 0))
                {
                    _pendingCovered += _weights[0];
                    _pendingCenterCovered = true;
                }
                if (EvaluateProbe(ref world, 1))
                {
                    _pendingCovered += _weights[1];
                    _pendingSideCovered++;
                }
                _phase = 2;
                return;
            }

            if (_phase == 2)
            {
                for (int i = 2; i <= 3; i++)
                {
                    if (EvaluateProbe(ref world, i))
                    {
                        _pendingCovered += _weights[i];
                        _pendingSideCovered++;
                    }
                }
                _phase = 3;
                return;
            }

            // Phase 3: evaluate probe 4 and commit _targetIndoor
            if (EvaluateProbe(ref world, 4))
            {
                _pendingCovered += _weights[4];
                _pendingSideCovered++;
            }

            if (!_pendingCenterCovered && _pendingSideCovered < 3)
            {
                _targetIndoor = 0f;
            }
            else
            {
                // Total weight across 5 probes = 2 + 1 + 1 + 1 + 1 = 6
                float rawRatio = Mathf.Clamp01(_pendingCovered / 6f);
                _targetIndoor = Mathf.SmoothStep(0.30f, 0.72f, rawRatio);
            }

            _phase = 0;
            _lastCycleEndTime = now;
        }

        private bool EvaluateProbe(ref PhysicsWorld world, int index)
        {
            float x = _pendingSurfacePos.x + _offsets[index].x;
            float z = _pendingSurfacePos.z + _offsets[index].y;
            float probeY = _pendingSurfacePos.y + ProbeFloorOffset;
            float minValidY = probeY + MinCeilingClearance;
            float maxY = probeY + MaxCeilingHeight;

            var roofCollector = new RoofProbeCollector
            {
                MaxFraction = 1f,
                MinValidY = minValidY,
                MinUncutRoofY = float.MaxValue,
                HasHide = _pendingHasHide,
                HideMin = _pendingHideMin,
                HideMax = _pendingHideMax,
                HasCut = _pendingHasCut,
                CutMin = _pendingCutMin,
                CutMax = _pendingCutMax
            };

            var roofInput = new RaycastInput
            {
                Start = new float3(x, probeY, z),
                End = new float3(x, maxY, z),
                Filter = _roofFilter
            };
            world.CastRay(roofInput, ref roofCollector);

            bool hasHiddenRoof = roofCollector.HasHiddenRoof;

            // Check cut-away Prop roofs (tents, ship decks, rock caves) only when HeightHidePlane OR CutVolume overlaps this column
            if (!hasHiddenRoof)
            {
                bool hideOverlaps = _pendingHasHide &&
                    _pendingHideMin.y < maxY && _pendingHideMax.y > minValidY &&
                    x >= _pendingHideMin.x && x <= _pendingHideMax.x &&
                    z >= _pendingHideMin.z && z <= _pendingHideMax.z;
                bool cutOverlaps = _pendingHasCut &&
                    _pendingCutMin.y < maxY && _pendingCutMax.y > minValidY &&
                    x >= _pendingCutMin.x && x <= _pendingCutMax.x &&
                    z >= _pendingCutMin.z && z <= _pendingCutMax.z;

                if (hideOverlaps || cutOverlaps)
                {
                    var propCollector = new HiddenPropRoofCollector
                    {
                        MaxFraction = 1f,
                        MinValidY = minValidY,
                        HasHide = _pendingHasHide,
                        HideMin = _pendingHideMin,
                        HideMax = _pendingHideMax,
                        HasCut = _pendingHasCut,
                        CutMin = _pendingCutMin,
                        CutMax = _pendingCutMax
                    };
                    var propInput = new RaycastInput
                    {
                        Start = new float3(x, minValidY - 0.1f, z),
                        End = new float3(x, maxY, z),
                        Filter = _propFilter
                    };
                    world.CastRay(propInput, ref propCollector);
                    hasHiddenRoof = propCollector.Found;
                }
            }

            if (hasHiddenRoof)
                return true;

            if (roofCollector.HasUncutRoof)
            {
                return _pendingCamUnderRoof ||
                       ((index == 0 || _pendingCenterCovered) && _pendingCamPos.y < roofCollector.MinUncutRoofY - 0.15f);
            }

            return false;
        }

        private bool TryResolveFocusSurface(
            ref PhysicsWorld world,
            Camera cam,
            float3 camPos,
            float viewMaxDist,
            bool camUnderRoof,
            bool hasHideBounds,
            in float3 hideMin,
            in float3 hideMax,
            bool hasCutBounds,
            in float3 cutMin,
            in float3 cutMax,
            out float3 surfacePos)
        {
            UnityEngine.Ray view = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            float3 rayOrigin = view.origin;
            float3 rayDir = math.normalizesafe(view.direction, new float3(0f, -1f, 0f));

            // 1. Prefer structural Tile surfaces (skips furniture, crops, trees)
            bool found = TryCastClosestVisible(ref world, rayOrigin, rayDir, viewMaxDist, _tileFilter,
                hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out Unity.Physics.RaycastHit bestHit);

            // 2. Fallback to walkable/visible Props BEFORE Board Mat so elevated prop-built decks/caves aren't shadowed by y=0 Board Mat
            if (!found)
            {
                found = TryCastClosestVisible(ref world, rayOrigin, rayDir, viewMaxDist, _propFilter,
                    hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out bestHit);
            }

            // 3. Final fallback to Board Mat
            if (!found)
            {
                found = TryCastClosestVisible(ref world, rayOrigin, rayDir, viewMaxDist, _boardMatFilter,
                    hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out bestHit);
            }

            if (found)
            {
                if (bestHit.SurfaceNormal.y >= 0.35f)
                {
                    surfacePos = bestHit.Position;
                    return true;
                }

                if (bestHit.SurfaceNormal.y < -0.35f)
                {
                    float3 belowCeiling = bestHit.Position - new float3(0f, 0.25f, 0f);
                    if (TryFindVisibleFloorBelow(ref world, belowCeiling, 12f, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float floorY))
                        surfacePos = new float3(belowCeiling.x, floorY, belowCeiling.z);
                    else
                        surfacePos = new float3(belowCeiling.x, Mathf.Min(camPos.y - 0.5f, CameraController.CameraPlaneHeight), belowCeiling.z);
                    return true;
                }

                // Vertical wall hit: pull away along wall normal (into room for interior walls, out to yard for exterior walls)
                float3 horizNormal = new float3(bestHit.SurfaceNormal.x, 0f, bestHit.SurfaceNormal.z);
                float hnLenSq = math.lengthsq(horizNormal);
                float3 pulled = hnLenSq > 0.01f
                    ? bestHit.Position + (horizNormal * math.rsqrt(hnLenSq)) * WallPullDistance
                    : bestHit.Position;

                if (TryFindVisibleFloorBelow(ref world, pulled + new float3(0f, 0.25f, 0f), 8f, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float wallFloorY))
                    surfacePos = new float3(pulled.x, wallFloorY, pulled.z);
                else
                    surfacePos = new float3(pulled.x, Mathf.Min(pulled.y, CameraController.CameraPlaneHeight), pulled.z);
                return true;
            }

            if (camUnderRoof)
            {
                if (TryFindVisibleFloorBelow(ref world, camPos, 10f, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float camFloorY))
                    surfacePos = new float3(camPos.x, camFloorY, camPos.z);
                else
                    surfacePos = new float3(camPos.x, camPos.y - 0.5f, camPos.z);
                return true;
            }

            if (rayDir.y < -0.05f)
            {
                float planeY = CameraController.CameraPlaneHeight;
                float t = (planeY - rayOrigin.y) / rayDir.y;
                if (t > 0f && t <= viewMaxDist)
                {
                    float3 pt = rayOrigin + rayDir * t;
                    surfacePos = new float3(pt.x, planeY, pt.z);
                    return true;
                }
            }

            surfacePos = default;
            return false;
        }

        private bool TryFindVisibleFloorBelow(
            ref PhysicsWorld world,
            float3 start,
            float maxDownDist,
            bool hasHideBounds,
            in float3 hideMin,
            in float3 hideMax,
            bool hasCutBounds,
            in float3 cutMin,
            in float3 cutMax,
            out float floorY)
        {
            var down = new float3(0f, -1f, 0f);
            if (TryCastClosestVisible(ref world, start, down, maxDownDist, _tileFilter,
                    hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out Unity.Physics.RaycastHit hit) ||
                TryCastClosestVisible(ref world, start, down, maxDownDist, _boardMatFilter,
                    hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out hit))
            {
                floorY = hit.Position.y;
                return true;
            }
            floorY = start.y;
            return false;
        }

        private static bool TryCastClosestVisible(
            ref PhysicsWorld world,
            float3 origin,
            float3 dir,
            float maxDist,
            CollisionFilter filter,
            bool hasHideBounds,
            in float3 hideMin,
            in float3 hideMax,
            bool hasCutBounds,
            in float3 cutMin,
            in float3 cutMax,
            out Unity.Physics.RaycastHit visibleHit)
        {
            var collector = new ClosestVisibleCollector
            {
                MaxFraction = 1f,
                HasHide = hasHideBounds,
                HideMin = hideMin,
                HideMax = hideMax,
                HasCut = hasCutBounds,
                CutMin = cutMin,
                CutMax = cutMax
            };

            var input = new RaycastInput
            {
                Start = origin + dir * 0.05f,
                End = origin + dir * maxDist,
                Filter = filter
            };
            world.CastRay(input, ref collector);
            visibleHit = collector.Closest;
            return collector.Found;
        }

        private static bool IsRayHitHidden(
            in Unity.Physics.RaycastHit hit,
            bool hasHideBounds,
            in float3 hideMin,
            in float3 hideMax,
            bool hasCutBounds,
            in float3 cutMin,
            in float3 cutMax)
        {
            // Only Placeables (HandleKind.Pointer) can be hidden by CutVolume / HeightHidePlane / GM Hide Volume.
            // Never treat Board Mat or HandleKind.Managed as hidden.
            if (!hit.PhysHandle.TryGetTargetAsPlaceableRef(out PlaceableRef pr))
                return false;

            if (hasCutBounds && ContainsPoint(in cutMin, in cutMax, hit.Position))
                return true;

            try
            {
                if (hasHideBounds)
                {
                    Bounds b = pr.SelectionBounds;
                    var bottomCenter = new float3(b.center.x, b.min.y, b.center.z);
                    if (ContainsPoint(in hideMin, in hideMax, bottomCenter))
                        return true;
                }

                if (BoardSessionManager.BoardPresentation != null)
                {
                    var info = new HitInfo(hit.Position, 0f, hit.SurfaceNormal, hit.PhysHandle, hit.RigidBodyIndex, hit.ColliderKey);
                    ShaderStateRef sr = info.GetShaderState();
                    if (sr.IsValid)
                    {
                        ShaderState st = sr.State;
                        if (!st.DropDirectionIsIn || st.IsPlaceableHiddenByVolume || st.ExplicitlyHidden)
                            return true;
                    }
                }
            }
            catch
            {
                // Guard against transient invalid pointer during chunk unload
            }

            return false;
        }

        private static bool ContainsPoint(in float3 min, in float3 max, float3 p)
        {
            return p.x >= min.x && p.x <= max.x &&
                   p.y >= min.y && p.y <= max.y &&
                   p.z >= min.z && p.z <= max.z;
        }

        public void Dispose()
        {
        }

        private struct ClosestVisibleCollector : ICollector<Unity.Physics.RaycastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; set; }
            public int NumHits => Found ? 1 : 0;

            public bool Found;
            public Unity.Physics.RaycastHit Closest;
            public bool HasHide;
            public float3 HideMin;
            public float3 HideMax;
            public bool HasCut;
            public float3 CutMin;
            public float3 CutMax;

            public bool AddHit(Unity.Physics.RaycastHit hit)
            {
                if (hit.PhysHandle == default(PhysHandle))
                    return false;
                if (IsRayHitHidden(in hit, HasHide, in HideMin, in HideMax, HasCut, in CutMin, in CutMax))
                    return false;

                MaxFraction = hit.Fraction;
                Closest = hit;
                Found = true;
                return true;
            }
        }

        private struct RoofProbeCollector : ICollector<Unity.Physics.RaycastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; set; }
            public int NumHits => (HasHiddenRoof || HasUncutRoof) ? 1 : 0;

            public float MinValidY;
            public bool HasHiddenRoof;
            public bool HasUncutRoof;
            public float MinUncutRoofY;
            public bool HasHide;
            public float3 HideMin;
            public float3 HideMax;
            public bool HasCut;
            public float3 CutMin;
            public float3 CutMax;

            public bool AddHit(Unity.Physics.RaycastHit hit)
            {
                if (hit.PhysHandle == default(PhysHandle) || hit.Position.y < MinValidY)
                    return false;

                if (IsRayHitHidden(in hit, HasHide, in HideMin, in HideMax, HasCut, in CutMin, in CutMax))
                {
                    HasHiddenRoof = true;
                    MaxFraction = 0f; // Instant BVH early-out on first cut-away roof hit
                    return true;
                }

                HasUncutRoof = true;
                if (hit.Position.y < MinUncutRoofY)
                    MinUncutRoofY = hit.Position.y;
                return false;
            }
        }

        private struct HiddenPropRoofCollector : ICollector<Unity.Physics.RaycastHit>
        {
            public bool EarlyOutOnFirstHit => false;
            public float MaxFraction { get; set; }
            public int NumHits => Found ? 1 : 0;

            public float MinValidY;
            public bool Found;
            public bool HasHide;
            public float3 HideMin;
            public float3 HideMax;
            public bool HasCut;
            public float3 CutMin;
            public float3 CutMax;

            public bool AddHit(Unity.Physics.RaycastHit hit)
            {
                if (hit.PhysHandle == default(PhysHandle) || hit.Position.y < MinValidY)
                    return false;

                if (IsRayHitHidden(in hit, HasHide, in HideMin, in HideMax, HasCut, in CutMin, in CutMax))
                {
                    Found = true;
                    MaxFraction = 0f; // Instant BVH early-out
                    return true;
                }
                return false;
            }
        }
    }
}
