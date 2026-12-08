using System.Reflection;
using UnityEngine;

// Makes spawn / destroy distances and lava sizes follow what the camera can actually see, so every screen
// shape (PC, phones, tablets) works without hand-tuned numbers per device.
//
// How: the four screen corners are projected onto horizontal planes (the lava surface and the height of the
// tallest platforms) to get the visible area in world units. This is measured once with the PC camera at the
// reference aspect (16:9) and again for the real screen; the PC values set in the Inspector are then adjusted
// by the difference:
//     distance = pcValue + (visibleNow - visibleAtReference)
//     width    = pcValue * (visibleWidthNow / visibleWidthAtReference)
// so the PC view stays exactly as tuned and other screens only add what they can see beyond it.
//
// It does not edit the other scripts: private fields of WordGenerator / ChasingLava are written by name,
// so if one of those fields is renamed, update the names in the "Field names" section below.
[DefaultExecutionOrder(1000)]   // after ResponsiveCamera, the pools and the generator have run Start()
public class ViewAdaptiveDistances : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Camera cam;
    [SerializeField] private CameraMovement cameraMovement;
    [SerializeField] private Transform player;
    [SerializeField] private WordGenerator worldGenerator;
    [SerializeField] private ChasingLava chasingLava;
    [Tooltip("The lava floor chunk in the scene; every pooled chunk using the same material is resized too")]
    [SerializeField] private Renderer lavaFloor;
    [Tooltip("The chasing lava wave")]
    [SerializeField] private Transform lavaWave;

    [Header("Reference (the PC view everything else is based on)")]
    [Tooltip("Aspect ratio the PC values were tuned for")]
    [SerializeField] private float referenceAspect = 16f / 9f;

    [Header("Visible Area")]
    [SerializeField] private float lavaSurfaceHeight = 0f;
    [Tooltip("Height of the tallest platform tops, so tall objects never pop in at the screen edges")]
    [SerializeField] private float tallestObjectHeight = 8f;
    [Tooltip("Used when a screen corner looks above the horizon and never reaches the ground")]
    [SerializeField] private float maxViewDistance = 150f;

    [Header("Rules")]
    [Tooltip("Never go below the PC values, even on screens that see less than the PC")]
    [SerializeField] private bool keepPcValuesAsMinimum = true;
    [SerializeField] private bool adaptDistances = true;
    [SerializeField] private bool adaptLavaFloorWidth = true;
    [SerializeField] private bool adaptLavaWave = true;

    [Header("Optional: keep the PC framing on any aspect ratio")]
    [Tooltip("Off by default so it doesn't fight your own camera setup (e.g. ResponsiveCamera)")]
    [SerializeField] private bool fitCameraToReference = false;

    // Field names in the other scripts (written by reflection, those scripts are not modified)
    private const string PlatformSpawnField = "platformSpawnDistance";
    private const string PlatformDestroyField = "platformDestroyDistance";
    private const string LavaSpawnField = "lavaPlaneSpawnDistance";
    private const string LavaDestroyField = "lavaPlaneDestroyDistance";
    private const string WaveSpawnField = "spawnDistance";
    private const string WaveChaseField = "chaseDistance";

    private struct VisibleArea
    {
        public float ahead;      // world units in front of the player (towards the camera)
        public float behind;     // world units behind the player
        public float halfWidth;  // world units to the furthest visible side
    }

    // PC values from the Inspector
    private float pcPlatformSpawn, pcPlatformDestroy, pcLavaSpawn, pcLavaDestroy, pcWaveSpawn, pcWaveChase;
    private float pcFloorScaleX = 1f, pcWaveScaleX = 1f, pcVerticalFov;
    private VisibleArea reference;
    private VisibleArea current;

    private Material floorMaterial;
    private Vector2Int lastScreen;
    private float lastFov, lastZOffset;

    private void Awake()
    {
        if (cam == null) cam = Camera.main;

        // Capture the PC setup before any other script (e.g. ResponsiveCamera) changes the camera in Start
        pcVerticalFov = cam.fieldOfView;
        if (worldGenerator != null)
        {
            pcPlatformSpawn = GetFloat(worldGenerator, PlatformSpawnField);
            pcPlatformDestroy = GetFloat(worldGenerator, PlatformDestroyField);
            pcLavaSpawn = GetFloat(worldGenerator, LavaSpawnField);
            pcLavaDestroy = GetFloat(worldGenerator, LavaDestroyField);
        }
        if (chasingLava != null)
        {
            pcWaveSpawn = GetFloat(chasingLava, WaveSpawnField);
            pcWaveChase = GetFloat(chasingLava, WaveChaseField);
        }
        if (lavaFloor != null)
        {
            floorMaterial = lavaFloor.sharedMaterial;
            pcFloorScaleX = lavaFloor.transform.localScale.x;
        }
        if (lavaWave != null)
        {
            pcWaveScaleX = lavaWave.localScale.x;
        }

        // What the PC camera sees at the reference aspect
        cam.aspect = referenceAspect;
        reference = Measure();
        cam.ResetAspect();
    }

    private void Start()
    {
        Recalculate();
    }

    private void LateUpdate()
    {
        // Rotating the device, resizing the window or another script changing the camera -> recalculate
        float zOffset = cameraMovement != null ? cameraMovement.zOffset : 0f;
        if (Screen.width != lastScreen.x || Screen.height != lastScreen.y ||
            !Mathf.Approximately(cam.fieldOfView, lastFov) || !Mathf.Approximately(zOffset, lastZOffset))
        {
            Recalculate();
        }
    }

    public void Recalculate()
    {
        lastScreen = new Vector2Int(Screen.width, Screen.height);

        if (fitCameraToReference)
        {
            FitCamera();
        }

        lastFov = cam.fieldOfView;
        lastZOffset = cameraMovement != null ? cameraMovement.zOffset : 0f;

        current = Measure();

        if (adaptDistances) ApplyDistances();
        if (adaptLavaFloorWidth) ApplyLavaFloorWidth();
        if (adaptLavaWave) ApplyLavaWave();
    }

    // ---------- Measuring ----------

    private VisibleArea Measure()
    {
        float playerZ = player.position.z;

        // Where the camera sits once CameraMovement has caught up (it only follows on Z)
        Vector3 settledOffset = Vector3.zero;
        if (cameraMovement != null)
        {
            settledOffset = new Vector3(0f, 0f, playerZ + cameraMovement.zOffset - cam.transform.position.z);
        }

        float minZ = float.MaxValue, maxZ = float.MinValue, maxAbsX = 0f;
        foreach (float height in new[] { lavaSurfaceHeight, lavaSurfaceHeight + tallestObjectHeight })
        {
            var plane = new Plane(Vector3.up, new Vector3(0f, height, 0f));
            foreach (Vector2 corner in new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) })
            {
                Ray ray = cam.ViewportPointToRay(corner);
                ray.origin += settledOffset;
                Vector3 p = plane.Raycast(ray, out float d) && d < maxViewDistance ? ray.GetPoint(d) : ray.GetPoint(maxViewDistance);
                minZ = Mathf.Min(minZ, p.z);
                maxZ = Mathf.Max(maxZ, p.z);
                maxAbsX = Mathf.Max(maxAbsX, Mathf.Abs(p.x - player.position.x));
            }
        }

        return new VisibleArea
        {
            ahead = Mathf.Max(0f, maxZ - playerZ),
            behind = Mathf.Max(0f, playerZ - minZ),
            halfWidth = Mathf.Max(maxAbsX, 0.01f),
        };
    }

    // ---------- Applying ----------

    private void ApplyDistances()
    {
        if (worldGenerator == null) return;
        float extraAhead = current.ahead - reference.ahead;
        float extraBehind = current.behind - reference.behind;
        SetFloat(worldGenerator, PlatformSpawnField, Offset(pcPlatformSpawn, extraAhead));
        SetFloat(worldGenerator, PlatformDestroyField, Offset(pcPlatformDestroy, extraBehind));
        SetFloat(worldGenerator, LavaSpawnField, Offset(pcLavaSpawn, extraAhead));
        SetFloat(worldGenerator, LavaDestroyField, Offset(pcLavaDestroy, extraBehind));
    }

    private void ApplyLavaFloorWidth()
    {
        if (lavaFloor == null || floorMaterial == null) return;
        float scaleX = Scale(pcFloorScaleX, current.halfWidth / reference.halfWidth);

        // The scene chunk plus every pooled copy (they share the floor material). Only X changes,
        // so the chunk length along Z (used for chunk spacing) stays the same.
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (r.sharedMaterial != floorMaterial || r.transform.parent != null) continue;
            Vector3 s = r.transform.localScale;
            r.transform.localScale = new Vector3(scaleX, s.y, s.z);
        }
    }

    private void ApplyLavaWave()
    {
        if (lavaWave != null)
        {
            Vector3 s = lavaWave.localScale;
            lavaWave.localScale = new Vector3(Scale(pcWaveScaleX, current.halfWidth / reference.halfWidth), s.y, s.z);
        }

        // Spawn further back when more is visible behind the player; the chase distance moves with it,
        // otherwise ChasingLava would switch the wave off as soon as it spawns
        if (chasingLava != null)
        {
            float extraBehind = current.behind - reference.behind;
            SetFloat(chasingLava, WaveSpawnField, Offset(pcWaveSpawn, extraBehind));
            SetFloat(chasingLava, WaveChaseField, Offset(pcWaveChase, extraBehind));
        }
    }

    // Keeps the PC framing: never narrower than the reference horizontal view, never shorter than the
    // reference vertical view. Wider screens keep the PC height, narrower ones zoom out to keep the PC width.
    private void FitCamera()
    {
        float refHalfV = pcVerticalFov * 0.5f * Mathf.Deg2Rad;
        float refHalfH = Mathf.Atan(Mathf.Tan(refHalfV) * referenceAspect);
        float vFovForWidth = 2f * Mathf.Atan(Mathf.Tan(refHalfH) / cam.aspect) * Mathf.Rad2Deg;
        cam.fieldOfView = Mathf.Max(pcVerticalFov, vFovForWidth);
    }

    // ---------- Helpers ----------

    private float Offset(float pcValue, float extra)
    {
        return keepPcValuesAsMinimum ? pcValue + Mathf.Max(0f, extra) : Mathf.Max(0f, pcValue + extra);
    }

    private float Scale(float pcValue, float ratio)
    {
        return keepPcValuesAsMinimum ? pcValue * Mathf.Max(1f, ratio) : pcValue * ratio;
    }

    private static float GetFloat(object target, string fieldName)
    {
        FieldInfo field = FindField(target, fieldName);
        return field != null ? (float)field.GetValue(target) : 0f;
    }

    private static void SetFloat(object target, string fieldName, float value)
    {
        FieldInfo field = FindField(target, fieldName);
        if (field != null) field.SetValue(target, value);
    }

    private static FieldInfo FindField(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (field == null || field.FieldType != typeof(float))
        {
            Debug.LogWarning($"ViewAdaptiveDistances: float field '{fieldName}' not found on {target.GetType().Name}. Was it renamed?");
            return null;
        }
        return field;
    }
}
