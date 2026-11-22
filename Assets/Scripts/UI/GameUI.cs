using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// HUD (distance + session best), pause menu and death screen.
// Call GameUI.PlayerDied() when the player dies.
public class GameUI : MonoBehaviour
{
    public static GameUI Instance { get; private set; }

    // Best distance of this session. Survives "Play Again" (scene reload), reset when going to the main menu.
    public static int SessionBest { get; private set; }

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Behaviour[] disableWhilePaused;

    [Header("HUD")]
    [SerializeField] private TMP_Text distanceText;
    [SerializeField] private TMP_Text bestText;

    [Header("Mobile HUD")]
    [SerializeField] private TMP_Text mobileDistanceText;
    [SerializeField] private TMP_Text mobileBestText;
    [SerializeField] private GameObject mobileBestLabel;

    [Header("Swipe Up Hint")]
    [SerializeField] private RectTransform swipeHint;
    [SerializeField] private CanvasGroup swipeHintGroup;
    [SerializeField] private RectTransform swipeArrow;
    [SerializeField] private CanvasGroup swipeArrowGroup;
    [SerializeField] private int swipeHintShowCount = 3;
    [SerializeField] private float swipeArrowTravel = 110f;
    [SerializeField] private float swipeArrowCycle = 0.9f;

    [Header("Cancel Jump Hint")]
    [SerializeField] private PlayerMovement playerMovement;
    [SerializeField] private CanvasGroup cancelHint;
    [SerializeField] private TMP_Text cancelKeyText;
    [SerializeField] private string keyboardCancelKey = "E";
    [SerializeField] private string mouseCancelKey = "RIGHT CLICK";
    [SerializeField] private float hintFadeSpeed = 8f;

    [Header("Pause Menu")]
    [SerializeField] private CanvasGroup pauseMenu;
    [SerializeField] private RectTransform pausePanel;
    [Tooltip("Scene loaded by the Main Menu button (must be in Build Settings)")]
    [SerializeField] private string mainMenuScene = "";

    [Header("Death Screen")]
    [SerializeField] private CanvasGroup deathScreen;
    [SerializeField] private RectTransform deathPanel;
    [SerializeField] private TMP_Text deathDistanceText;
    [SerializeField] private TMP_Text deathBestText;
    [SerializeField] private GameObject newHighScore;

    [Header("Feel")]
    [SerializeField] private float panelAnimTime = 0.25f;
    [SerializeField] private float distancePop = 1.12f;

    private int distance;
    private int runBest;
    private int bestBeforeRun;
    private bool isPaused;
    private bool isDead;
    private RectTransform distanceRect;
    private float popTimer;
    private bool? hintShowsMouse;
    private bool isMobile;
    private bool swipeHintVisible;
    private float swipeHintTimer;
    private float swipeArrowStartY;

    private static int swipeHintsShown;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        SessionBest = 0;
        Instance = null;
        swipeHintsShown = 0;
    }

    // Call this when the player dies
    public static void PlayerDied()
    {
        if (Instance != null)
        {
            Instance.ShowDeathScreen();
        }
    }

    // Call this from your main menu if the best should be cleared there too
    public static void ResetSessionBest()
    {
        SessionBest = 0;
    }

    private void Awake()
    {
        Instance = this;
        isMobile = UnityEngine.Device.Application.isMobilePlatform;
        if (isMobile)
        {
            distanceText = mobileDistanceText;
            bestText = mobileBestText;
        }

        distanceRect = distanceText.rectTransform;
        HideInstant(pauseMenu);
        HideInstant(deathScreen);
        cancelHint.alpha = 0f;
        swipeHintGroup.alpha = 0f;
        swipeArrowStartY = swipeArrow.anchoredPosition.y;
        Time.timeScale = 1f;
    }

    private void Start()
    {
        bestBeforeRun = SessionBest;
        distance = -1;
        UpdateHud(force: true);

        if (isMobile)
        {
            bool hasBest = bestBeforeRun > 0;
            mobileBestLabel.SetActive(hasBest);
            mobileBestText.gameObject.SetActive(hasBest);
        }

        playerMovement.TouchChargeStarted += ShowSwipeHint;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }

        if (playerMovement != null)
        {
            playerMovement.TouchChargeStarted -= ShowSwipeHint;
        }
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (!isDead && keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            if (isPaused) Resume();
            else Pause();
        }

        if (!isDead)
        {
            UpdateHud(force: false);
        }

        UpdateCancelHint();
        UpdateSwipeHint();

        // Little pop on the distance counter whenever it goes up
        if (popTimer > 0f)
        {
            popTimer = Mathf.Max(0f, popTimer - Time.unscaledDeltaTime);
            float t = popTimer / 0.2f;
            distanceRect.localScale = Vector3.one * Mathf.Lerp(1f, distancePop, t * t);
        }
    }

    private void UpdateHud(bool force)
    {
        int current = Mathf.Max(0, Mathf.FloorToInt(player.position.z/5));
        if (current == distance && !force)
        {
            return;
        }

        if (current > distance && !force)
        {
            popTimer = 0.2f;
        }

        distance = current;
        runBest = Mathf.Max(runBest, distance);
        SessionBest = Mathf.Max(SessionBest, runBest);
        distanceText.text = Meters(distance);
        bestText.text = Meters(SessionBest);
    }

    // Shown while charging; says E or RIGHT CLICK depending on the device the player used last
    private void UpdateCancelHint()
    {
        bool show = playerMovement.IsChargingJump && !playerMovement.UsingTouch && !isPaused && !isDead;
        cancelHint.alpha = Mathf.MoveTowards(cancelHint.alpha, show ? 1f : 0f, hintFadeSpeed * Time.unscaledDeltaTime);

        bool mouse = playerMovement.UsingMouse;
        if (hintShowsMouse != mouse)
        {
            hintShowsMouse = mouse;
            cancelKeyText.text = mouse ? mouseCancelKey : keyboardCancelKey;
        }
    }

    private void ShowSwipeHint(Vector2 screenPosition)
    {
        if (swipeHintsShown >= swipeHintShowCount)
        {
            return;
        }

        swipeHintsShown++;
        swipeHintVisible = true;
        swipeHintTimer = 0f;

        RectTransform area = (RectTransform)swipeHint.parent;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPosition, null, out Vector2 localPoint);

        Rect bounds = area.rect;
        Vector2 size = swipeHint.rect.size;
        Vector2 pivot = swipeHint.pivot;
        localPoint.x = Mathf.Clamp(localPoint.x, bounds.xMin + size.x * pivot.x, bounds.xMax - size.x * (1f - pivot.x));
        localPoint.y = Mathf.Clamp(localPoint.y, bounds.yMin + size.y * pivot.y, bounds.yMax - size.y * (1f - pivot.y));
        swipeHint.localPosition = localPoint;
    }

    private void UpdateSwipeHint()
    {
        if (!playerMovement.IsChargingJump || isPaused || isDead)
        {
            swipeHintVisible = false;
        }

        swipeHintGroup.alpha = Mathf.MoveTowards(swipeHintGroup.alpha, swipeHintVisible ? 1f : 0f, hintFadeSpeed * Time.unscaledDeltaTime);
        if (swipeHintGroup.alpha <= 0f)
        {
            return;
        }

        swipeHintTimer += Time.unscaledDeltaTime;
        float cycle = Mathf.Repeat(swipeHintTimer, swipeArrowCycle) / swipeArrowCycle;
        float eased = 1f - Mathf.Pow(1f - cycle, 2f);
        swipeArrow.anchoredPosition = new Vector2(swipeArrow.anchoredPosition.x, swipeArrowStartY + swipeArrowTravel * eased);
        swipeArrowGroup.alpha = Mathf.Sin(cycle * Mathf.PI);
    }

    // ---------- Pause ----------

    public void Pause()
    {
        if (isPaused || isDead) return;
        isPaused = true;
        SetGameplayRunning(false);
        StartCoroutine(ShowPanel(pauseMenu, pausePanel));
    }

    public void Resume()
    {
        if (!isPaused) return;
        isPaused = false;
        HideInstant(pauseMenu);
        SetGameplayRunning(true);
    }

    public void GoToMainMenu()
    {
        Time.timeScale = 1f;
        ResetSessionBest();
        if (string.IsNullOrEmpty(mainMenuScene))
        {
            Debug.LogWarning("GameUI: set 'Main Menu Scene' on the GameUI component to load your main menu.");
            return;
        }
        SceneManager.LoadScene(mainMenuScene);
    }

    // ---------- Death ----------

    public void ShowDeathScreen()
    {
        if (isDead) return;
        isDead = true;
        if (isPaused)
        {
            isPaused = false;
            HideInstant(pauseMenu);
        }

        UpdateHud(force: true);
        bool beatBest = runBest > bestBeforeRun;
        deathDistanceText.text = Meters(runBest);
        deathBestText.text = Meters(SessionBest);
        newHighScore.SetActive(beatBest);

        SetGameplayRunning(false);
        AudioManager.OnPlayerDied();   // death sound + music fades out
        StartCoroutine(ShowPanel(deathScreen, deathPanel));
        StartCoroutine(CountUp(deathDistanceText, runBest));
    }

    public void PlayAgain()
    {
        Time.timeScale = 1f;
        if (AudioManager.Instance != null)
        {
            AudioManager.Instance.PlayMusicFromStart();
        }
        Scene scene = SceneManager.GetActiveScene();
        SceneManager.LoadScene(scene.buildIndex >= 0 ? scene.buildIndex : 0);
    }

    // ---------- Helpers ----------

    private static string Meters(int value)
    {
        return $"{value}<size=60%> m</size>";
    }

    private void SetGameplayRunning(bool running)
    {
        Time.timeScale = running ? 1f : 0f;
        foreach (Behaviour b in disableWhilePaused)
        {
            if (b != null) b.enabled = running;
        }
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }
    }

    private static void HideInstant(CanvasGroup group)
    {
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;
        group.gameObject.SetActive(false);
    }

    private IEnumerator ShowPanel(CanvasGroup group, RectTransform panel)
    {
        group.gameObject.SetActive(true);
        group.interactable = true;
        group.blocksRaycasts = true;

        float t = 0f;
        while (t < 1f)
        {
            t = Mathf.Min(1f, t + Time.unscaledDeltaTime / panelAnimTime);
            float eased = 1f - Mathf.Pow(1f - t, 3f);
            group.alpha = eased;
            // Slight overshoot so the panel "lands"
            float s = t < 1f ? Mathf.LerpUnclamped(0.85f, 1f, 1f + 2.2f * Mathf.Pow(t - 1f, 3f) + 1.2f * Mathf.Pow(t - 1f, 2f)) : 1f;
            panel.localScale = Vector3.one * s;
            yield return null;
        }
    }

    private IEnumerator CountUp(TMP_Text text, int target)
    {
        float duration = Mathf.Clamp(target / 60f, 0.3f, 1f);
        float t = 0f;
        while (t < 1f)
        {
            t = Mathf.Min(1f, t + Time.unscaledDeltaTime / duration);
            float eased = 1f - Mathf.Pow(1f - t, 2f);
            text.text = Meters(Mathf.RoundToInt(target * eased));
            yield return null;
        }
    }
}
