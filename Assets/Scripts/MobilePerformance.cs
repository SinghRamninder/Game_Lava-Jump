using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[DefaultExecutionOrder(1000)]
public class MobilePerformance : MonoBehaviour
{
    private const int MobileFrameRate = 60;

    [SerializeField] private float particleAmount = 0.5f;
    [SerializeField] private Volume postProcessVolume;

    private bool isMobile = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void SetFrameRate()
    {
        if (!UnityEngine.Device.Application.isMobilePlatform)
        {
            return;
        }

        int refreshRate = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
        if (refreshRate <= 0)
        {
            Application.targetFrameRate = MobileFrameRate;
            return;
        }

        int divider = Mathf.Max(1, Mathf.CeilToInt(refreshRate / (float)MobileFrameRate));
        Application.targetFrameRate = refreshRate / divider;
    }

    private void Awake()
    {
        isMobile = UnityEngine.Device.Application.isMobilePlatform;
    }

    private void Start()
    {
        if (!isMobile)
        {
            return;
        }

        foreach (ParticleSystem particles in FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            ParticleSystem.EmissionModule emission = particles.emission;
            if (emission.rateOverTimeMultiplier <= 0f)
            {
                continue;
            }

            emission.rateOverTimeMultiplier *= particleAmount;

            ParticleSystem.NoiseModule noise = particles.noise;
            noise.quality = ParticleSystemNoiseQuality.Low;
        }

        if (postProcessVolume != null && postProcessVolume.profile.TryGet(out Bloom bloom))
        {
            bloom.highQualityFiltering.value = false;
        }
    }
}
