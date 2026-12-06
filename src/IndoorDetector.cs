using System;
using Bouncyrock.Physics;
using DataModel;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace TSCustomLut
{
    /// <summary>
    /// Lightweight, gameplay-height roof/ceiling detector for TaleSpire interiors.
    /// Runs at 10 Hz using persistent NativeList buffers (zero managed GC, never truncates BVH hits):
    /// 1. Traces the screen-center view ray (scaled to camera farClipPlane for Ortho/TopDown support) past
    ///    HeightHidePlane/CutVolume-hidden tiles to resolve the actual visible structural floor/surface.
    /// 2. Casts 5 tight upward probes (R = 0.70m) from above that floor against Tile + TileHidden + PropsHidden
    ///    (plus cut-away Props roofs when a slice is active, excluding visible outdoor trees):
    ///    - Roofs hidden by HeightHidePlane (DropDirectionIsIn == false / BottomCenter in HideCubeBounds),
    ///      CutVolume, or GM Hide Volume (IsPlaceableHiddenByVolume) qualify at ANY camera height.
    ///    - Uncut visible ceilings qualify only when the physical camera itself is underneath a ceiling OR
    ///      is below the ceiling while the screen center itself is covered (prevents outdoor false positives).
    /// </summary>
    internal sealed class IndoorDetector : IDisposable
    {
        private const float SampleInterval = 0.10f;
        private const float BoundsInterval = 0.75f;
        private const float ProbeRadius = 0.70f;
        private const float WallPullDistance = 0.90f; // > ProbeRadius + 0.15m so side probes never poke back behind walls
        private const float ProbeFloorOffset = 0.25f;
        private const float MinCeilingClearance = 0.40f; // 0.65m total clearance catches standard 2m & low cave ceilings
        private const float MinViewRayDistance = 250f;
        private const float SmoothSpeed = 4.5f;

        private readonly CollisionFilter _visibleTileSurfaceFilter =
            BouncePhysicsLayers.GetQueryFilterByLayerNames("Tile", "Board Mat");
        private readonly CollisionFilter _visiblePropSurfaceFilter =
            BouncePhysicsLayers.GetQueryFilterByLayerNames("Props");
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

        private NativeList<HitInfo> _viewHits;
        private NativeList<HitInfo> _roofHits;
        private bool _disposed;

        private Aabb _bounds;
        private bool _hasBounds;
        private float _nextBoundsRefresh;
        private float _nextSampleTime;
        private float _targetIndoor;
        private float _smoothedIndoor;

        public float IndoorFactor => _smoothedIndoor;

        private void EnsureBuffers()
        {
            if (_disposed) return;
            if (!_viewHits.IsCreated)
                _viewHits = new NativeList<HitInfo>(128, Allocator.Persistent);
            if (!_roofHits.IsCreated)
                _roofHits = new NativeList<HitInfo>(64, Allocator.Persistent);
        }

        public void Reset()
        {
            _hasBounds = false;
            _nextBoundsRefresh = 0f;
            _nextSampleTime = 0f;
            _targetIndoor = 0f;
            _smoothedIndoor = 0f;
        }

        public float Update(Camera cam, bool enabled)
        {
            if (!enabled || _disposed || cam == null)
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
                _targetIndoor = SampleIndoorCoverage(cam, now);
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.25f);
            float alpha = 1f - Mathf.Exp(-dt * SmoothSpeed);
            _smoothedIndoor = Mathf.Lerp(_smoothedIndoor, _targetIndoor, alpha);
            if (_smoothedIndoor < 0.002f) _smoothedIndoor = 0f;
            return _smoothedIndoor;
        }

        private float SampleIndoorCoverage(Camera cam, float now)
        {
            if (!PhysicsEngine.TryGetDefaultEngine(out PhysicsEngine engine) || !engine.PhysicsWorld.IsCreated)
                return 0f;

            EnsureBuffers();
            if (!_viewHits.IsCreated || !_roofHits.IsCreated)
                return 0f;

            if (engine.PhysicsWorld.Bodies.Length > 0 && (!_hasBounds || now >= _nextBoundsRefresh))
            {
                _bounds = engine.PhysicsWorld.CollisionWorld.CalculateAabb();
                _nextBoundsRefresh = now + BoundsInterval;
                _hasBounds = _bounds.Max.y >= _bounds.Min.y;
            }

            // Read live HeightHidePlane and CutVolume bounds once per sample (plain float3 min/max avoids ECalls)
            Vector3 hideSize = Shader.GetGlobalVector(GlobalShaderData.ID_HideCubeBoundsSize);
            bool hasHideBounds = hideSize.x > 0.1f && hideSize.y > 0.1f && hideSize.z > 0.1f;
            float3 hideMin = float3.zero;
            float3 hideMax = float3.zero;
            if (hasHideBounds)
            {
                Vector3 hideCenter = Shader.GetGlobalVector(GlobalShaderData.ID_HideCubeBoundsCenter);
                Vector3 half = hideSize * 0.5f;
                hideMin = hideCenter - half;
                hideMax = hideCenter + half;
            }

            bool hasCutBounds = CameraController.TryGetCutVolume(out CutVolume cutVol, out Bounds cutBounds) &&
                                cutVol != null && cutVol.Active;
            float3 cutMin = hasCutBounds ? (float3)cutBounds.min : float3.zero;
            float3 cutMax = hasCutBounds ? (float3)cutBounds.max : float3.zero;

            float3 camPos = cam.transform.position;
            var up = new float3(0f, 1f, 0f);
            float baseCeilingTop = _hasBounds ? (_bounds.Max.y + 1.5f) : (camPos.y + 80f);

            // Check whether the physical camera itself is directly underneath a structural roof/ceiling
            bool camUnderRoof = false;
            float camMaxDist = Mathf.Max(baseCeilingTop - (camPos.y + 0.1f), 40f);
            int camRoofCount = engine.RaycastNonAlloc(new float3(camPos.x, camPos.y + 0.1f, camPos.z), up, _roofHits, camMaxDist, _roofFilter);
            for (int h = 0; h < camRoofCount; h++)
            {
                if (_roofHits[h].point.y >= camPos.y + 0.2f)
                {
                    camUnderRoof = true;
                    break;
                }
            }

            // Stage 1: Resolve actual visible floor/surface at the center of the screen
            float viewMaxDist = Mathf.Max(MinViewRayDistance, cam.farClipPlane + 50f);
            if (!TryResolveFocusSurface(engine, cam, camPos, viewMaxDist, camUnderRoof,
                    hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float3 surfacePos))
                return 0f;

            float probeY = surfacePos.y + ProbeFloorOffset;
            float ceilingTop = Mathf.Max(baseCeilingTop, probeY + 80f);
            float maxDist = ceilingTop - probeY;
            if (maxDist <= MinCeilingClearance)
                return 0f;

            // Stage 2: Cast 5 tight upward roof probes around the visible focus surface (center probe first)
            float covered = 0f;
            float totalWeight = 0f;
            bool centerCovered = false;
            int sideCoveredCount = 0;
            bool checkCutProps = hasHideBounds || hasCutBounds;

            for (int i = 0; i < _offsets.Length; i++)
            {
                float x = surfacePos.x + _offsets[i].x;
                float z = surfacePos.z + _offsets[i].y;
                float w = _weights[i];
                totalWeight += w;

                var origin = new float3(x, probeY, z);
                bool hasHiddenRoof = false;
                bool hasUncutRoof = false;
                float minUncutRoofY = float.MaxValue;

                // Single multi-hit pass over Tile + TileHidden + PropsHidden (never blocked by lower columns/arches)
                int roofCount = engine.RaycastNonAlloc(origin, up, _roofHits, maxDist, _roofFilter);
                for (int h = 0; h < roofCount; h++)
                {
                    HitInfo hit = _roofHits[h];
                    if (hit.point.y < probeY + MinCeilingClearance)
                        continue;

                    if (IsHitHidden(in hit, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax))
                    {
                        hasHiddenRoof = true;
                        break;
                    }

                    hasUncutRoof = true;
                    if (hit.point.y < minUncutRoofY)
                        minUncutRoofY = hit.point.y;
                }

                // Also recognize cut-away Prop roofs (tents, rock caves, ship decks) without ever triggering on visible outdoor trees
                if (!hasHiddenRoof && checkCutProps)
                {
                    int propRoofCount = engine.RaycastNonAlloc(origin, up, _roofHits, maxDist, _visiblePropSurfaceFilter);
                    for (int h = 0; h < propRoofCount; h++)
                    {
                        HitInfo hit = _roofHits[h];
                        if (hit.point.y < probeY + MinCeilingClearance)
                            continue;

                        if (IsHitHidden(in hit, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax))
                        {
                            hasHiddenRoof = true;
                            break;
                        }
                    }
                }

                bool probeCovered = false;
                if (hasHiddenRoof)
                {
                    // Roof is explicitly cut away (HeightHidePlane / CutVolume / GM Hide Volume) -> indoors at ANY camera height
                    probeCovered = true;
                }
                else if (hasUncutRoof)
                {
                    // Uncut roof (cave/tunnel/un-sliced room): only indoors if camera itself is under a roof
                    // OR camera is lower than the ceiling while looking directly into the covered center
                    if (camUnderRoof || ((i == 0 || centerCovered) && camPos.y < minUncutRoofY - 0.15f))
                        probeCovered = true;
                }

                if (probeCovered)
                {
                    covered += w;
                    if (i == 0) centerCovered = true;
                    else sideCoveredCount++;
                }
            }

            // Require either the view center itself to be covered OR >= 3 side probes covered
            // (eliminates outdoor courtyard / exterior L-corner false positives from 1-2 stray edge probes)
            if (!centerCovered && sideCoveredCount < 3)
                return 0f;

            float rawRatio = totalWeight > 0f ? Mathf.Clamp01(covered / totalWeight) : 0f;
            return Mathf.SmoothStep(0.30f, 0.72f, rawRatio);
        }

        private bool TryResolveFocusSurface(
            PhysicsEngine engine,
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

            // Prefer structural Tile / Board Mat surfaces so tables, beds, bars, crops, and trees never lift probeY
            bool found = TryFindClosestVisibleHit(engine, view, viewMaxDist, _visibleTileSurfaceFilter,
                hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out HitInfo bestHit);

            // Fallback to Props only for boards/rooms constructed purely from props with no underlying tiles
            if (!found)
            {
                found = TryFindClosestVisibleHit(engine, view, viewMaxDist, _visiblePropSurfaceFilter,
                    hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out bestHit);
            }

            if (found)
            {
                if (bestHit.normal.y >= 0.35f)
                {
                    // Walkable floor, terrain, or steep exterior roof top
                    surfacePos = bestHit.point;
                    return true;
                }

                if (bestHit.normal.y < -0.35f)
                {
                    // Looking up at the underside of an overhead ceiling: drop down to the floor beneath it
                    float3 belowCeiling = bestHit.point - new float3(0f, 0.25f, 0f);
                    if (TryFindVisibleFloorBelow(engine, belowCeiling, 12f, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float floorY))
                        surfacePos = new float3(belowCeiling.x, floorY, belowCeiling.z);
                    else
                        surfacePos = new float3(belowCeiling.x, Mathf.Min(camPos.y - 0.5f, CameraController.CameraPlaneHeight), belowCeiling.z);
                    return true;
                }

                // Vertical wall hit: pull away along the wall's horizontal normal (into the room for interior walls,
                // or away into the open yard for exterior walls) and snap down to the visible floor
                float3 horizNormal = new float3(bestHit.normal.x, 0f, bestHit.normal.z);
                float hnLenSq = math.lengthsq(horizNormal);
                float3 pulled = hnLenSq > 0.01f
                    ? bestHit.point + (horizNormal * math.rsqrt(hnLenSq)) * WallPullDistance
                    : bestHit.point;

                if (TryFindVisibleFloorBelow(engine, pulled + new float3(0f, 0.25f, 0f), 8f, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float wallFloorY))
                    surfacePos = new float3(pulled.x, wallFloorY, pulled.z);
                else
                    surfacePos = new float3(pulled.x, Mathf.Min(pulled.y, CameraController.CameraPlaneHeight), pulled.z);
                return true;
            }

            // No direct surface hit (e.g. looking out a window from inside a room, or looking at empty cut-away void)
            if (camUnderRoof)
            {
                if (TryFindVisibleFloorBelow(engine, camPos, 10f, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax, out float camFloorY))
                    surfacePos = new float3(camPos.x, camFloorY, camPos.z);
                else
                    surfacePos = new float3(camPos.x, camPos.y - 0.5f, camPos.z);
                return true;
            }

            if (view.direction.y < -0.05f)
            {
                float planeY = CameraController.CameraPlaneHeight;
                float t = (planeY - view.origin.y) / view.direction.y;
                if (t > 0f && t <= viewMaxDist)
                {
                    Vector3 pt = view.GetPoint(t);
                    surfacePos = new float3(pt.x, planeY, pt.z);
                    return true;
                }
            }

            surfacePos = default;
            return false;
        }

        private bool TryFindClosestVisibleHit(
            PhysicsEngine engine,
            UnityEngine.Ray ray,
            float maxDist,
            CollisionFilter filter,
            bool hasHideBounds,
            in float3 hideMin,
            in float3 hideMax,
            bool hasCutBounds,
            in float3 cutMin,
            in float3 cutMax,
            out HitInfo bestHit)
        {
            int count = engine.RaycastNonAlloc(ray, _viewHits, maxDist, filter);
            bool found = false;
            float bestDist = float.MaxValue;
            bestHit = default;

            for (int i = 0; i < count; i++)
            {
                HitInfo hit = _viewHits[i];
                if (hit.distance < 0.05f || hit.distance >= bestDist)
                    continue;
                if (IsHitHidden(in hit, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax))
                    continue;

                bestDist = hit.distance;
                bestHit = hit;
                found = true;
            }
            return found;
        }

        private bool TryFindVisibleFloorBelow(
            PhysicsEngine engine,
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
            int count = engine.RaycastNonAlloc(start, new float3(0f, -1f, 0f), _viewHits, maxDownDist, _visibleTileSurfaceFilter);
            bool found = false;
            float bestDist = float.MaxValue;
            floorY = start.y;

            for (int i = 0; i < count; i++)
            {
                HitInfo hit = _viewHits[i];
                if (hit.distance >= bestDist)
                    continue;
                if (IsHitHidden(in hit, hasHideBounds, in hideMin, in hideMax, hasCutBounds, in cutMin, in cutMax))
                    continue;

                bestDist = hit.distance;
                floorY = hit.point.y;
                found = true;
            }
            return found;
        }

        private static bool IsHitHidden(
            in HitInfo hit,
            bool hasHideBounds,
            in float3 hideMin,
            in float3 hideMax,
            bool hasCutBounds,
            in float3 cutMin,
            in float3 cutMax)
        {
            if (hasCutBounds && ContainsPoint(in cutMin, in cutMax, hit.point))
                return true;

            if (hit.GetTarget() == HandleKind.Pointer)
            {
                try
                {
                    if (hasHideBounds)
                    {
                        PlaceableRef pr = hit.GetTargetAsPlaceable();
                        if (pr.IsCreated)
                        {
                            // Match HidePlaneUpdatePlaceableJob exactly: SelectionBounds.BottomCenter()
                            Bounds b = pr.SelectionBounds;
                            var bottomCenter = new float3(b.center.x, b.min.y, b.center.z);
                            if (ContainsPoint(in hideMin, in hideMax, bottomCenter))
                                return true;
                        }
                    }

                    if (BoardSessionManager.BoardPresentation != null)
                    {
                        ShaderStateRef sr = hit.GetShaderState();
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
            if (_disposed) return;
            _disposed = true;
            if (_viewHits.IsCreated) _viewHits.Dispose();
            if (_roofHits.IsCreated) _roofHits.Dispose();
        }
    }
}
