using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// シーン遷移の演出（画面を隠す → シーンを読み込む → 画面を見せる）。Fader.Transition に入れると差し替えられる
public interface ISceneTransition
{
    // 演出の部品を root（画面いっぱいの、いちばん手前のキャンバス）の下に作る。最初に1回だけ呼ばれる
    void Build(RectTransform root);
    // fromScene → toScene の遷移でこの演出を使うか。false なら黒いフェードになる（起動直後もいつも黒いフェード）
    bool Plays(string fromScene, string toScene);
    // 画面を隠す（終わったら完全に隠れていること）
    IEnumerator Cover();
    // 画面を見せる（終わったら何も残っていないこと）
    IEnumerator Reveal();
}

// フェードイン・フェードアウト付きのシーン遷移を担当する。
// ゲーム起動時に自動で1個だけ作られ、シーンをまたいで残る。
// シーンに置いたり、ゲームオブジェクトに付けたりする必要はない。
// 演出は Transition（ISceneTransition）で差し替えられる。何も入っていなければ黒いフェード
public class Fader : MonoBehaviour
{
    const float FadeOutTime = 0.4f;   // 暗くなる時間（秒）
    const float FadeInTime = 0.4f;    // 明るくなる時間（秒）

    static Fader instance;
    static ISceneTransition transition;

    CanvasGroup group;
    RectTransform root;
    ISceneTransition built;   // root の下に組み立て済みの演出
    bool busy;
    // 黒い画像で画面を隠している濃さ（0 = 見えている、1 = 真っ暗）
    float m_blackAlpha;

    // フェード中（シーン遷移の途中・遷移後に明るくなるまで）か。開始演出などを明るくなってから始めるのに使う
    public static bool IsBusy => instance != null && instance.busy;

    // 画面が完全に隠れているか（起動直後の黒・シーン遷移で覆いきってから、明け始めるまで）
    public static bool Covered { get; private set; }

    // 画面が隠れている間にやっておきたい重い準備（読み込み・画像作りなど）。全部終わるまで画面を明けない。
    // Covered のときだけ頼めて、頼めたら true（見えているときは false。呼んだ側で StartCoroutine などにする）。
    // 途中の yield return は、どれも「1フレーム待つ」になる
    static readonly System.Collections.Generic.Queue<IEnumerator> s_hiddenWorks = new System.Collections.Generic.Queue<IEnumerator>();
    public static bool AddHiddenWork(IEnumerator work)
    {
        if (!Covered || work == null) return false;
        s_hiddenWorks.Enqueue(work);
        return true;
    }

    // 頼まれた準備を順番に進める。1つが失敗しても、画面が隠れたままにならないように次へ進む
    static IEnumerator RunHiddenWorks()
    {
        while (s_hiddenWorks.Count > 0)
        {
            var work = s_hiddenWorks.Dequeue();
            while (true)
            {
                bool more = false;
                try { more = work.MoveNext(); }
                catch (System.Exception e) { Debug.LogException(e); }
                if (!more) break;
                yield return null;
            }
        }
    }

    // 黒い画像で画面を隠している濃さ（0 = 見えている、1 = 真っ暗）。
    // OnGUI の IMGUI はオーバーレイのキャンバスより手前に描かれるため、
    // 必殺技ゲージなど OnGUI の UI を黒フェードと一緒に消すのに使う。
    public static float BlackAlpha => instance != null ? instance.m_blackAlpha : 0.0f;

    // フェードの色(Nakagawa)。既定は黒。起動時（BeforeSceneLoad）などに入れておく（途中で変えてもすぐ反映される）。
    // 名前は BlackAlpha・"Black" のままだが、色を変えたときはその色で画面を覆っている濃さになる
    static Color s_fadeColor = Color.black;
    Image m_fadeImage;
    public static Color FadeColor
    {
        get => s_fadeColor;
        set
        {
            s_fadeColor = value;
            if (instance != null && instance.m_fadeImage != null) instance.m_fadeImage.color = value;
        }
    }

    // フェードの時間(Nakagawa)。0 以下なら既定（FadeOutTime / FadeInTime）を使う
    public static float FadeOutDuration = 0f;
    public static float FadeInDuration = 0f;
    static float OutTime => FadeOutDuration > 0f ? FadeOutDuration : FadeOutTime;
    static float InTime => FadeInDuration > 0f ? FadeInDuration : FadeInTime;

    // シーン遷移の演出。null で黒いフェード。起動時（BeforeSceneLoad）などに入れておく
    public static ISceneTransition Transition
    {
        get => transition;
        set => transition = value;
    }

    // 最初のシーンが読み込まれる前に、自動でフェード用オブジェクトを作る
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        if (instance != null) return;

        s_hiddenWorks.Clear();
        Covered = true;   // 起動直後は真っ黒
        var go = new GameObject("Fader");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<Fader>();
    }

    // フェードしながらシーン遷移する（遷移中の呼び出しは無視）
    public static void Load(string sceneName)
    {
        if (instance == null)
        {
            SceneManager.LoadScene(sceneName);
            return;
        }

        if (instance.busy) return;
        instance.StartCoroutine(instance.Run(sceneName));
    }

    // 遷移演出の調整用(Nakagawa)：シーンは切り替えずに、fromScene → toScene の演出だけを試しに流す。
    // 隠したあと holdTime 秒そのまま見せてから明ける。演出が無い・この組み合わせで使わない・遷移中なら false
    // （黒いフェードは試さない。演出の調整用で、ローカルプレイの遷移の動きには関わらない）
    public static bool PreviewTransition(string fromScene, string toScene, float holdTime = 0.5f)
    {
        if (instance == null || instance.busy) return false;
        var t = instance.Current();
        if (t == null || !t.Plays(fromScene, toScene)) return false;
        instance.StartCoroutine(instance.RunPreview(t, holdTime));
        return true;
    }

    IEnumerator RunPreview(ISceneTransition t, float holdTime)
    {
        busy = true;
        bool navWas = EventSystem.current == null || EventSystem.current.sendNavigationEvents;
        if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = false;

        BlackVisible(false);
        m_blackAlpha = 0f;
        group.alpha = 1f;
        group.blocksRaycasts = true;
        yield return t.Cover();
        for (float w = 0f; w < holdTime; w += Time.unscaledDeltaTime) yield return null;
        yield return t.Reveal();
        group.blocksRaycasts = false;

        if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = navWas;
        busy = false;
    }

    void Awake()
    {
        // 画面全体を覆う黒い画像を、コードで作る
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32767;   // 何よりも手前に表示

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        gameObject.AddComponent<GraphicRaycaster>();   // フェード中のマウスクリックを遮る

        group = gameObject.AddComponent<CanvasGroup>();
        group.alpha = 1f;   // 最初は真っ黒（起動直後にフェードインさせるため）

        var imageObject = new GameObject("Black", typeof(RectTransform));
        imageObject.transform.SetParent(transform, false);

        var rect = (RectTransform)imageObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var image = imageObject.AddComponent<Image>();
        // ストーリー用・起動対策(Yurube): 起動直後の白画面を防ぐため、初回フェードイン前だけは黒幕から始める
        image.color = Color.black;
        m_fadeImage = image;

        // 差し替えの演出を入れる場所（黒い画像より手前）
        root = new GameObject("Transition", typeof(RectTransform)).GetComponent<RectTransform>();
        root.SetParent(transform, false);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;
    }

    // 演出が入っていれば組み立てる（入れ替わっていたら作り直す）。使うなら黒い画像は隠す
    ISceneTransition Current()
    {
        if (transition != built)
        {
            foreach (Transform c in root) Destroy(c.gameObject);
            built = transition;
            if (built != null) built.Build(root);
        }
        return built;
    }

    void Start()
    {
        // 起動した最初のシーンをフェードインで見せる
        StartCoroutine(FirstFadeIn());
    }

    IEnumerator FirstFadeIn()
    {
        busy = true;
        Current();   // 演出の部品は先に作っておく（起動直後は黒いフェード）
        yield return null;
        yield return RunHiddenWorks();
        Covered = false;
        yield return Fade(1f, 0f, InTime);
        if (m_fadeImage != null) m_fadeImage.color = s_fadeColor;
        busy = false;
    }

    IEnumerator Run(string sceneName)
    {
        busy = true;

        // フェード中にコントローラーで別の項目を押されないようにする
        if (EventSystem.current != null)
        {
            EventSystem.current.sendNavigationEvents = false;
        }

        var t = Current();
        if (t != null && !t.Plays(SceneManager.GetActiveScene().name, sceneName)) t = null;   // この組み合わせは黒いフェード

        var priorityWas = Application.backgroundLoadingPriority;

        // まず画面を隠しきる（積み木は、覆いきって止まるまで待つ）。
        // そのあとで読み込みを始めるので、読み込み中の重さは「止まった画面」の裏に隠れる。
        if (t != null)
        {
            BlackVisible(false);
            m_blackAlpha = 0f;   // 黒は使わない（演出が画面を隠す）
            group.alpha = 1f;
            group.blocksRaycasts = true;
            yield return t.Cover();   // 隠す
        }
        else yield return Fade(0f, 1f, OutTime);   // 暗くする

        Covered = true;

        // 隠れて止まってから、読み込みと有効化をまとめて行う
        Application.backgroundLoadingPriority = ThreadPriority.High;
        var operation = LoadSceneAsync(sceneName);
        while (operation != null && !operation.isDone) yield return null;
        Application.backgroundLoadingPriority = priorityWas;

        // シーンが有効になった直後のフレームは、新しいシーンの Start（UI・カメラの組み立てなど）で重くなりやすい。
        // 明け始める前に、まだ画面を隠したまま数フレーム待って、フェードインの1フレーム目にカクつきが出ないようにする。
        yield return null;
        yield return null;

        // 新しいシーンや AssetPreloader から頼まれた準備を、隠れている間に済ませる
        yield return RunHiddenWorks();

        // シーンを切り替えると、エンジンが未使用アセットの解放（Resources.UnloadUnusedAssets）を自動で走らせる。
        // これがメインスレッドで数百 ms かかることがあり、しかも走るタイミングはエンジン任せ。
        // フェードイン中に当たると一瞬カクつくので、画面を隠している間に自分で走らせて終わりを待つ。
        var unload = Resources.UnloadUnusedAssets();
        while (unload != null && !unload.isDone) yield return null;
        // 新しいシーンの Start で増えたゴミも、隠れている間に回収しておく（明け始めの GC を避ける）
        System.GC.Collect();
        yield return null;
        yield return null;

        Covered = false;
        if (t != null)
        {
            yield return t.Reveal();   // 見せる
            group.blocksRaycasts = false;
        }
        else yield return Fade(1f, 0f, InTime);    // 明るくする

        busy = false;
    }

    void BlackVisible(bool on)
    {
        var black = transform.Find("Black");
        if (black != null) black.gameObject.SetActive(on);
    }

    // Build Settings に入っていないシーンも、エディタ上では名前で開けるようにする（ビルドでは登録が必要）
    static AsyncOperation LoadSceneAsync(string sceneName)
    {
#if UNITY_EDITOR
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets(sceneName + " t:Scene"))
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) != sceneName) continue;
                Debug.LogWarning($"シーン {sceneName} は Build Settings に入っていません（エディタでは開けますが、ビルドでは登録が必要です）");
                return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Single));
            }
        }
#endif
        return SceneManager.LoadSceneAsync(sceneName);
    }

    IEnumerator Fade(float from, float to, float time)
    {
        BlackVisible(true);
        group.blocksRaycasts = true;
        group.alpha = from;
        m_blackAlpha = from;

        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            group.alpha = Mathf.Lerp(from, to, t / time);
            m_blackAlpha = group.alpha;
            yield return null;
        }

        group.alpha = to;
        m_blackAlpha = to;
        group.blocksRaycasts = to > 0f;
    }
}
