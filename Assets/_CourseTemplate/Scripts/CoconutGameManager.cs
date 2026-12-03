using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Self-contained Coconut game controller for the OptiTrack template.
///
/// It uses the template's existing InputManager and TrackedPropController
/// for live prop translation and tracking detection. It does not change
/// either of those template scripts.
///
/// This component also handles spawning, falling objects, catches, scoring,
/// waves, pause/game over, the optional fall indicators, and the UI.
/// No additional Coconut-specific component script is required.
/// </summary>
public class CoconutGameManager : MonoBehaviour
{
    private enum ItemType
    {
        Duck,
        Bomb
    }

    private class LiveItem
    {
        public GameObject gameObject;
        public Collider collider;
        public Renderer renderer;
        public ItemType type;
        public GameObject indicator;
        public float age;
        public float fallSpeed;
    }

    [Header("Template References")]
    [SerializeField] private TrackedPropController trackedCatcher;
    [SerializeField] private Collider catcherCollider;
    [SerializeField] private InputManager inputManager;
    [SerializeField] private AudioSource audioSource;

    [Header("Play Area")]
    [SerializeField] private BoxCollider playAreaBounds;
    [SerializeField] private Transform floorReference;
    [SerializeField] private float fallbackFloorHeight = 0f;
    [SerializeField] private float outOfBoundsGracePeriod = 3f;

    [Header("Prefabs")]
    [SerializeField] private GameObject duckPrefab;
    [SerializeField] private GameObject bombPrefab;
    [SerializeField] private GameObject fallIndicatorPrefab;

    [Header("Spawning and Falling")]
    [SerializeField] private float spawnHeight = 5f;
    [SerializeField] private float spawnEdgePadding = 0.25f;
    [SerializeField] private float duckFallSpeed = 2f;
    [SerializeField] private float bombFallSpeed = 3f;
    [SerializeField] private float objectLifetime = 10f;

    [Header("Optional Fall Indicator Appearance")]
    [SerializeField] private Color duckIndicatorColor = new Color(1f, 0.72f, 0.1f);
    [SerializeField] private Color bombIndicatorColor = Color.red;
    [SerializeField] private float indicatorVerticalOffset = 0.02f;

    [Header("Waves")]
    [Min(1)] [SerializeField] private int configuredWaveCount = 10;
    [Min(0)] [SerializeField] private int ducksPerWave = 20;
    [SerializeField] private float minimumSpawnDelay = 0.5f;
    [SerializeField] private float maximumSpawnDelay = 2f;
    [SerializeField] private float waveBreakDelay = 6f;
    [SerializeField] private float countdownStepDuration = 1f;

    [Header("Scoring")]
    [SerializeField] private int duckScore = 100;
    [SerializeField] private int bombPenalty = 300;
    [Range(1, 5)] [SerializeField] private int maximumChain = 5;
    [SerializeField] private float chainMultiplierStep = 0.05f;
    [SerializeField] private float maximumMultiplier = 1.2f;

    [Header("Audio Clips")]
    [SerializeField] private AudioClip objectSpawnSound;
    [SerializeField] private AudioClip duckCatchSound;
    [SerializeField] private AudioClip bombCatchSound;
    [SerializeField] private AudioClip duckMissSound;
    [SerializeField] private AudioClip gameStartEndSound;
    [SerializeField] private AudioClip newWaveSound;

    [Header("UI Panels")]
    [SerializeField] private CanvasGroup menuCanvasGroup;
    [SerializeField] private GameObject mainMenuPanel;
    [SerializeField] private GameObject pauseMenuPanel;
    [SerializeField] private GameObject scorecardPanel;

    [Header("Gameplay HUD Text")]
    [SerializeField] private TMP_Text waveText;
    [SerializeField] private TMP_Text difficultyText;
    [SerializeField] private TMP_Text scoreText;
    [SerializeField] private TMP_Text chainText;
    [SerializeField] private TMP_Text announcementText;

    [Header("Scorecard Text")]
    [SerializeField] private TMP_Text finalScoreText;
    [SerializeField] private TMP_Text ducksCaughtText;
    [SerializeField] private TMP_Text bombsCaughtText;
    [SerializeField] private TMP_Text ducksMissedText;
    [SerializeField] private TMP_Text maximumScoreText;
    [SerializeField] private TMP_Text leaderboardText;
    [SerializeField] private TMP_Text easterEggText;

    [Header("Startup")]
    [Tooltip("Sets the template InputManager to MocapLive after its Start method has run.")]
    [SerializeField] private bool forceLiveMocapOnStart = true;
    [Tooltip("Starts a run immediately instead of waiting for the Start button.")]
    [SerializeField] private bool startRunAutomatically = false;

    [Header("Leaderboard")]
    [Min(1)] [SerializeField] private int maximumLeaderboardEntries = 6;

    [Header("Runtime Information (Read Only During Play)")]
    [SerializeField] private int currentWave;
    [SerializeField] private int totalWaves;
    [SerializeField] private int currentDifficulty;
    [SerializeField] private int currentScore;
    [SerializeField] private int ducksCaught;
    [SerializeField] private int bombsCaught;
    [SerializeField] private int ducksMissed;
    [SerializeField] private int ducksSpawned;
    [SerializeField] private int bombsSpawned;
    [SerializeField] private int currentDuckChain;
    [SerializeField] private float currentMultiplier = 1f;
    [SerializeField] private int activeObjects;

    private const string LeaderboardKey = "CoconutLeaderboard";
    private const string InputModePreferenceKey = "LastInputMode";

    [Serializable]
    private class LeaderboardData
    {
        public List<int> scores = new List<int>();
    }

    private readonly List<int> leaderboardScores = new List<int>();
    private readonly List<LiveItem> liveItems = new List<LiveItem>();

    private int totalDucksSpawned;
    private int totalBombsSpawned;
    private float outOfBoundsTimer;
    private bool runActive;
    private bool gameOver;
    private bool isPaused;
    private Coroutine waveRoutine;

    public bool IsGameOver => gameOver;
    public bool IsPaused => isPaused;
    public int CurrentScore => currentScore;

    private IEnumerator Start()
    {
        Time.timeScale = 1f;

        if (trackedCatcher == null && inputManager != null)
            trackedCatcher = inputManager.trackedProp;
        if (catcherCollider == null && trackedCatcher != null)
            catcherCollider = trackedCatcher.GetComponentInChildren<Collider>();

        if (audioSource == null)
            audioSource = GetComponent<AudioSource>();
        if (audioSource == null && AudioManager.instance != null)
            audioSource = AudioManager.instance.audioSource;

        LoadLeaderboard();
        ShowMainMenu();

        // InputManager restores its saved mode in Start(). Wait one frame,
        // then apply the requested mode so its saved value cannot override it.
        yield return null;

        if (forceLiveMocapOnStart && inputManager != null)
        {
            inputManager.currentMode = InputManager.InputMode.MocapLive;
            PlayerPrefs.SetInt(InputModePreferenceKey, (int)InputManager.InputMode.MocapLive);
            PlayerPrefs.Save();
        }

        if (startRunAutomatically)
            StartRun();
    }

    private void Update()
    {
        if (!runActive || gameOver)
            return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (isPaused)
                ResumeGame();
            else
                PauseGame();
        }

        if (isPaused)
            return;

        UpdateLiveItems();
        CheckPlayArea();
        activeObjects = liveItems.Count;
    }

    private void OnDisable()
    {
        // Avoid leaving the entire Unity scene paused if this component is disabled.
        Time.timeScale = 1f;
    }

    // ---------------------------------------------------------------------
    // RUN / WAVE MANAGEMENT
    // ---------------------------------------------------------------------

    public void StartRun()
    {
        if (!ValidateSetup())
            return;

        StopWaveRoutine();
        ClearLiveItems();
        Time.timeScale = 1f;

        totalWaves = Mathf.Max(1, configuredWaveCount);
        currentWave = 1;
        currentDifficulty = 0;
        currentScore = 0;
        ducksCaught = 0;
        bombsCaught = 0;
        ducksMissed = 0;
        ducksSpawned = 0;
        bombsSpawned = 0;
        totalDucksSpawned = 0;
        totalBombsSpawned = 0;
        currentDuckChain = 0;
        currentMultiplier = 1f;
        outOfBoundsTimer = 0f;
        activeObjects = 0;
        isPaused = false;
        gameOver = false;
        runActive = true;

        PlaySound(gameStartEndSound);
        ShowGameplay();
        UpdateHUD();
        waveRoutine = StartCoroutine(RunWaves());
    }

    private bool ValidateSetup()
    {
        if (trackedCatcher == null)
        {
            Debug.LogError("CoconutGameManager: Assign Player_TrackedProp to Tracked Catcher.");
            return false;
        }

        if (catcherCollider == null)
            catcherCollider = trackedCatcher.GetComponentInChildren<Collider>();

        if (catcherCollider == null)
        {
            Debug.LogError("CoconutGameManager: Player_TrackedProp needs a Collider for catching items.");
            return false;
        }

        if (playAreaBounds == null)
        {
            Debug.LogError("CoconutGameManager: Assign the play-area BoxCollider.");
            return false;
        }

        if (duckPrefab == null || bombPrefab == null)
        {
            Debug.LogError("CoconutGameManager: Assign both the Duck Prefab and Bomb Prefab.");
            return false;
        }

        return true;
    }

    private IEnumerator RunWaves()
    {
        while (currentWave <= totalWaves && runActive && !gameOver)
        {
            currentDifficulty = currentWave - 1;
            PlaySound(newWaveSound);

            ducksSpawned = Mathf.Max(0, ducksPerWave - currentDifficulty);
            bombsSpawned = currentDifficulty;

            List<ItemType> waveItems = new List<ItemType>();
            for (int i = 0; i < ducksSpawned; i++)
                waveItems.Add(ItemType.Duck);
            for (int i = 0; i < bombsSpawned; i++)
                waveItems.Add(ItemType.Bomb);

            ShuffleWave(waveItems);
            UpdateHUD();

            for (int i = 0; i < waveItems.Count; i++)
            {
                if (!runActive || gameOver)
                    yield break;

                SpawnItem(waveItems[i]);
                activeObjects = liveItems.Count;
                UpdateHUD();

                if (i < waveItems.Count - 1)
                {
                    float delay = UnityEngine.Random.Range(
                        Mathf.Min(minimumSpawnDelay, maximumSpawnDelay),
                        Mathf.Max(minimumSpawnDelay, maximumSpawnDelay));
                    yield return new WaitForSeconds(delay);
                }
            }

            while (liveItems.Count > 0 && runActive && !gameOver)
                yield return null;

            if (!runActive || gameOver)
                yield break;

            if (currentWave >= totalWaves)
            {
                EndGame();
                yield break;
            }

            yield return new WaitForSeconds(waveBreakDelay);
            if (!runActive || gameOver)
                yield break;

            currentWave++;
            currentDifficulty = currentWave - 1;
            UpdateHUD();

            for (int count = 3; count >= 1; count--)
            {
                ShowWaveAnnouncement(count.ToString());
                yield return new WaitForSeconds(countdownStepDuration);
                if (!runActive || gameOver)
                    yield break;
            }

            ShowWaveAnnouncement("WAVE START");
            yield return new WaitForSeconds(countdownStepDuration);
            HideWaveAnnouncement();
        }
    }

    private void ShuffleWave(List<ItemType> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int randomIndex = UnityEngine.Random.Range(0, i + 1);
            ItemType temp = items[i];
            items[i] = items[randomIndex];
            items[randomIndex] = temp;
        }
    }

    // ---------------------------------------------------------------------
    // SPAWNING / FALLING / CATCHING
    // ---------------------------------------------------------------------

    private void SpawnItem(ItemType type)
    {
        GameObject prefab = type == ItemType.Duck ? duckPrefab : bombPrefab;
        Vector3 spawnPosition = GetRandomSpawnPosition();
        GameObject instance = Instantiate(prefab, spawnPosition, prefab.transform.rotation);

        // The manager moves spawned objects itself. Disable prefab physics so
        // gravity/collisions do not fight that movement.
        Rigidbody[] bodies = instance.GetComponentsInChildren<Rigidbody>(true);
        foreach (Rigidbody body in bodies)
        {
            body.isKinematic = true;
            body.useGravity = false;
        }

        Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
        foreach (Collider itemCollider in colliders)
            itemCollider.isTrigger = true;

        LiveItem item = new LiveItem
        {
            gameObject = instance,
            collider = instance.GetComponentInChildren<Collider>(),
            renderer = instance.GetComponentInChildren<Renderer>(),
            type = type,
            age = 0f,
            fallSpeed = type == ItemType.Duck ? duckFallSpeed : bombFallSpeed
        };

        if (fallIndicatorPrefab != null)
        {
            float floorY = GetFloorHeight();
            Vector3 indicatorPosition = new Vector3(
                spawnPosition.x,
                floorY + indicatorVerticalOffset,
                spawnPosition.z);

            item.indicator = Instantiate(
                fallIndicatorPrefab,
                indicatorPosition,
                Quaternion.Euler(90f, 0f, 0f));

            SpriteRenderer sprite = item.indicator.GetComponentInChildren<SpriteRenderer>();
            if (sprite != null)
                sprite.color = type == ItemType.Duck ? duckIndicatorColor : bombIndicatorColor;
        }

        liveItems.Add(item);
        if (type == ItemType.Duck)
            totalDucksSpawned++;
        else
            totalBombsSpawned++;

        PlaySound(objectSpawnSound);
    }

    private Vector3 GetRandomSpawnPosition()
    {
        // Pick X/Z within the BoxCollider's local dimensions, then convert
        // to world space. This also works if the play area is rotated.
        Vector3 center = playAreaBounds.center;
        Vector3 size = playAreaBounds.size;
        float halfWidth = size.x * 0.5f;
        float halfDepth = size.z * 0.5f;
        float paddingX = Mathf.Clamp(spawnEdgePadding, 0f, halfWidth);
        float paddingZ = Mathf.Clamp(spawnEdgePadding, 0f, halfDepth);

        float x = UnityEngine.Random.Range(
            center.x - halfWidth + paddingX,
            center.x + halfWidth - paddingX);
        float z = UnityEngine.Random.Range(
            center.z - halfDepth + paddingZ,
            center.z + halfDepth - paddingZ);

        Vector3 worldPosition = playAreaBounds.transform.TransformPoint(
            new Vector3(x, center.y, z));
        worldPosition.y = spawnHeight;
        return worldPosition;
    }

    private void UpdateLiveItems()
    {
        bool catcherReady =
            trackedCatcher != null &&
            trackedCatcher.IsActive() &&
            catcherCollider != null &&
            catcherCollider.enabled;

        float deltaTime = Time.deltaTime;
        float floorY = GetFloorHeight();

        for (int i = liveItems.Count - 1; i >= 0; i--)
        {
            LiveItem item = liveItems[i];
            if (item.gameObject == null)
            {
                DestroyIndicator(item);
                liveItems.RemoveAt(i);
                continue;
            }

            item.age += deltaTime;
            item.gameObject.transform.position += Vector3.down * item.fallSpeed * deltaTime;
            UpdateIndicator(item, floorY);

            Bounds itemBounds = GetItemBounds(item);

            // Use the template's active state to ensure an untracked prop
            // cannot catch objects. Bounds checking avoids requiring another
            // trigger script on Player_TrackedProp.
            if (catcherReady && catcherCollider.bounds.Intersects(itemBounds))
            {
                RegisterCatch(item.type);
                ResolveItemAt(i);
                continue;
            }

            if (itemBounds.min.y <= floorY || item.age >= objectLifetime)
            {
                if (item.type == ItemType.Duck)
                    RegisterMissedDuck();

                ResolveItemAt(i);
            }
        }
    }

    private Bounds GetItemBounds(LiveItem item)
    {
        if (item.collider != null)
            return item.collider.bounds;
        if (item.renderer != null)
            return item.renderer.bounds;
        return new Bounds(item.gameObject.transform.position, Vector3.one * 0.5f);
    }

    private void UpdateIndicator(LiveItem item, float floorY)
    {
        if (item.indicator == null || item.gameObject == null)
            return;

        Vector3 itemPosition = item.gameObject.transform.position;
        item.indicator.transform.position = new Vector3(
            itemPosition.x,
            floorY + indicatorVerticalOffset,
            itemPosition.z);
    }

    private void ResolveItemAt(int index)
    {
        LiveItem item = liveItems[index];
        DestroyIndicator(item);
        if (item.gameObject != null)
            Destroy(item.gameObject);
        liveItems.RemoveAt(index);
        activeObjects = liveItems.Count;
    }

    private void DestroyIndicator(LiveItem item)
    {
        if (item.indicator != null)
        {
            Destroy(item.indicator);
            item.indicator = null;
        }
    }

    private void ClearLiveItems()
    {
        for (int i = liveItems.Count - 1; i >= 0; i--)
        {
            DestroyIndicator(liveItems[i]);
            if (liveItems[i].gameObject != null)
                Destroy(liveItems[i].gameObject);
        }

        liveItems.Clear();
        activeObjects = 0;
    }

    private float GetFloorHeight()
    {
        return floorReference != null ? floorReference.position.y : fallbackFloorHeight;
    }

    // ---------------------------------------------------------------------
    // SCORING
    // ---------------------------------------------------------------------

    private void RegisterCatch(ItemType type)
    {
        if (gameOver)
            return;

        if (type == ItemType.Duck)
        {
            ducksCaught++;
            currentDuckChain = Mathf.Min(currentDuckChain + 1, Mathf.Max(1, maximumChain));
            currentMultiplier = Mathf.Min(
                maximumMultiplier,
                1f + ((currentDuckChain - 1) * chainMultiplierStep));

            currentScore += Mathf.RoundToInt(duckScore * currentMultiplier);
            PlaySound(duckCatchSound);
        }
        else
        {
            bombsCaught++;
            currentScore -= bombPenalty;
            ResetDuckChain();
            PlaySound(bombCatchSound);
        }

        UpdateHUD();
    }

    private void RegisterMissedDuck()
    {
        if (gameOver)
            return;

        ducksMissed++;
        ResetDuckChain();
        PlaySound(duckMissSound);
        UpdateHUD();
    }

    private void ResetDuckChain()
    {
        currentDuckChain = 0;
        currentMultiplier = 1f;
    }

    private void PlaySound(AudioClip clip)
    {
        if (audioSource != null && clip != null)
            audioSource.PlayOneShot(clip);
    }

    // ---------------------------------------------------------------------
    // PLAY AREA / PAUSE / GAME OVER
    // ---------------------------------------------------------------------

    private void CheckPlayArea()
    {
        if (trackedCatcher == null || playAreaBounds == null)
            return;

        Vector3 localPosition = playAreaBounds.transform.InverseTransformPoint(
            trackedCatcher.transform.position);

        Vector3 center = playAreaBounds.center;
        Vector3 size = playAreaBounds.size;
        bool insideX = Mathf.Abs(localPosition.x - center.x) <= size.x * 0.5f;
        bool insideZ = Mathf.Abs(localPosition.z - center.z) <= size.z * 0.5f;

        if (insideX && insideZ)
        {
            outOfBoundsTimer = 0f;
        }
        else
        {
            outOfBoundsTimer += Time.deltaTime;
            if (outOfBoundsTimer >= outOfBoundsGracePeriod)
                EndGame();
        }
    }

    public void PauseGame()
    {
        if (!runActive || gameOver || isPaused)
            return;

        isPaused = true;
        Time.timeScale = 0f;
        ShowPauseMenu();
    }

    public void ResumeGame()
    {
        if (!isPaused || gameOver)
            return;

        isPaused = false;
        Time.timeScale = 1f;
        ShowGameplay();
    }

    public void EndGame()
    {
        if (gameOver)
            return;

        gameOver = true;
        runActive = false;
        isPaused = false;
        StopWaveRoutine();
        ClearLiveItems();

        bool easterEgg = totalBombsSpawned > 0 &&
                         bombsCaught == totalBombsSpawned &&
                         ducksCaught == 0;
        if (easterEgg)
            currentScore = 9999;

        int maximumPossibleScore = CalculateMaximumScore();
        Time.timeScale = 0f;
        PlaySound(gameStartEndSound);
        ShowScorecard(currentScore, ducksCaught, bombsCaught, ducksMissed,
            maximumPossibleScore, easterEgg);
    }

    private int CalculateMaximumScore()
    {
        int maximum = 0;
        for (int i = 1; i <= totalDucksSpawned; i++)
        {
            int chain = Mathf.Min(i, Mathf.Max(1, maximumChain));
            float multiplier = Mathf.Min(
                maximumMultiplier,
                1f + ((chain - 1) * chainMultiplierStep));
            maximum += Mathf.RoundToInt(duckScore * multiplier);
        }
        return maximum;
    }

    public void ReturnToMenu()
    {
        StopWaveRoutine();
        runActive = false;
        isPaused = false;
        gameOver = false;
        ClearLiveItems();
        Time.timeScale = 1f;
        ShowMainMenu();
    }

    public void RestartRun()
    {
        StartRun();
    }

    private void StopWaveRoutine()
    {
        if (waveRoutine != null)
        {
            StopCoroutine(waveRoutine);
            waveRoutine = null;
        }
    }

    // ---------------------------------------------------------------------
    // UI
    // ---------------------------------------------------------------------

    private void ShowMainMenu()
    {
        SetMenuVisible(true);
        SetActivePanel(mainMenuPanel);
        HideWaveAnnouncement();
    }

    private void ShowGameplay()
    {
        SetMenuVisible(false);
        SetActivePanel(null);
        HideWaveAnnouncement();
    }

    private void ShowPauseMenu()
    {
        SetMenuVisible(true);
        SetActivePanel(pauseMenuPanel);
        HideWaveAnnouncement();
    }

    private void ShowScorecard(
        int finalScore,
        int ducks,
        int bombs,
        int missed,
        int maxPossible,
        bool easterEgg)
    {
        AddLeaderboardScore(finalScore);
        SetMenuVisible(true);
        SetActivePanel(scorecardPanel);
        HideWaveAnnouncement();

        if (finalScoreText != null) finalScoreText.text = $"SCORE: {finalScore}";
        if (ducksCaughtText != null) ducksCaughtText.text = $"DUCKS CAUGHT: {ducks}";
        if (bombsCaughtText != null) bombsCaughtText.text = $"BOMBS CAUGHT: {bombs}";
        if (ducksMissedText != null) ducksMissedText.text = $"DUCKS MISSED: {missed}";
        if (maximumScoreText != null) maximumScoreText.text = $"MAXIMUM POSSIBLE SCORE: {maxPossible}";

        if (easterEggText != null)
        {
            easterEggText.gameObject.SetActive(easterEgg);
            if (easterEgg)
                easterEggText.text = "SECRET BONUS!";
        }

        UpdateLeaderboardDisplay();
    }

    private void UpdateHUD()
    {
        if (waveText != null) waveText.text = $"WAVE: {currentWave}/{totalWaves}";
        if (difficultyText != null) difficultyText.text = $"DIFFICULTY: {currentDifficulty}";
        if (scoreText != null) scoreText.text = $"SCORE: {currentScore}";
        if (chainText != null) chainText.text = $"CHAIN: {currentDuckChain} ({currentMultiplier:F2}x)";
    }

    private void ShowWaveAnnouncement(string message)
    {
        if (announcementText == null)
            return;
        announcementText.text = message;
        announcementText.gameObject.SetActive(true);
    }

    private void HideWaveAnnouncement()
    {
        if (announcementText != null)
            announcementText.gameObject.SetActive(false);
    }

    private void SetActivePanel(GameObject panelToShow)
    {
        if (mainMenuPanel != null) mainMenuPanel.SetActive(mainMenuPanel == panelToShow);
        if (pauseMenuPanel != null) pauseMenuPanel.SetActive(pauseMenuPanel == panelToShow);
        if (scorecardPanel != null) scorecardPanel.SetActive(scorecardPanel == panelToShow);
    }

    private void SetMenuVisible(bool visible)
    {
        if (menuCanvasGroup == null)
            return;

        menuCanvasGroup.alpha = visible ? 1f : 0f;
        menuCanvasGroup.interactable = visible;
        menuCanvasGroup.blocksRaycasts = visible;
    }

    // ---------------------------------------------------------------------
    // LEADERBOARD / EXIT
    // ---------------------------------------------------------------------

    private void AddLeaderboardScore(int score)
    {
        leaderboardScores.Add(score);
        leaderboardScores.Sort((a, b) => b.CompareTo(a));

        int limit = Mathf.Max(1, maximumLeaderboardEntries);
        if (leaderboardScores.Count > limit)
            leaderboardScores.RemoveRange(limit, leaderboardScores.Count - limit);

        LeaderboardData data = new LeaderboardData();
        data.scores = new List<int>(leaderboardScores);
        PlayerPrefs.SetString(LeaderboardKey, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    private void LoadLeaderboard()
    {
        leaderboardScores.Clear();
        if (!PlayerPrefs.HasKey(LeaderboardKey))
            return;

        string json = PlayerPrefs.GetString(LeaderboardKey);
        if (string.IsNullOrEmpty(json))
            return;

        LeaderboardData data = JsonUtility.FromJson<LeaderboardData>(json);
        if (data != null && data.scores != null)
        {
            leaderboardScores.AddRange(data.scores);
            leaderboardScores.Sort((a, b) => b.CompareTo(a));
        }
    }

    private void UpdateLeaderboardDisplay()
    {
        if (leaderboardText == null)
            return;

        if (leaderboardScores.Count == 0)
        {
            leaderboardText.text = "NO SCORES YET";
            return;
        }

        string display = "TOP SCORES\n";
        for (int i = 0; i < leaderboardScores.Count; i++)
            display += $"{i + 1}. {leaderboardScores[i]}\n";
        leaderboardText.text = display;
    }

    public void ExitGame()
    {
        Time.timeScale = 1f;
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }
}
