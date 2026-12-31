# ネット対戦 引き継ぎメモ

最終更新: 2026-12-31（ステージの見た目の変更に合わせて NetStages を作り直した。下の「2026-12-31 の取り込み」）。しくみの変更は 2026-12-29 が最後（ネット対戦で気になる所をまとめて直した。下の「2026-12-29 気になる所をまとめて直した」。同じ日に、だるまおとしの必殺技・パッシブがクライアントに出なかったのと、開始待ちにキャラ・チームを変えたときの画面下の枠・頭の上の名札も直した。その前は「2026-12-12 の取り込み」）
担当: 末原（suehara）

このメモだけで作業を再開できるように、方針・現状・既知の問題・次のタスクをまとめています。
タスクの一覧と優先度は別ファイル「ネット対戦_タスク一覧.xlsx」（ユーザーが保管）にもあります。
他の人のスクリプトに手を入れるときの決まりは `Docs/SharedScriptRules.md`（案。タスク A-01）。

---

## 1. 前提（ユーザーと決めた仕様）

- つなぎ方: **まず同じ LAN 内で完成 → 後でインターネット越し（Unity Relay / Lobby）**
- 対応範囲: **本編と同じ一式**（メニュー → キャラ選択 → ステージ・ルール選択 → 試合（ストック/タイム/ゴースト）→ リザルト）
- 人数: 2〜4人。**1台に複数人・CPU の参加も入れる**
- 期間: 2〜3か月（2026年10月末〜1月ごろ）

## 2. 方式

- Netcode for GameObjects 2.13.3、Unity Transport。NetworkManager は NetStages シーンにある（シーン管理 ON）。
  再生中は NetworkManager が DontDestroyOnLoad に移る。
- **ホスト権威**。ホストだけがゲームのスクリプト（DarumaMatch の試合の進行、DarumaCharacter, TumikiBlock, DarumaHammer の当たり判定、ギミックの押し出しなど）を動かす。
  クライアントではそれらを無効にし、NetworkTransform（Authority: Server）で位置を受け取って表示するだけ。
  クライアントの Rigidbody は NetworkRigidbody が Kinematic にする。
- 入力は持ち主の端末で読み、RPC でホストへ送る。ホストでは `IDarumaCommandSource` として読まれる。
  **入力は1人分（NetPlayer）に付いていて、キャラクターではない**。キャラ・幽霊を出し直しても同じ入力を DarumaMatch がつなぐ。
- **ローカル用とネット用のプレハブを分ける**。ローカル用（例: `Nakahira/Player/Prefabs/DarumaCharacter.prefab`）には
  ネット部品を付けない。付けると NetworkRigidbody が Kinematic にしてローカルプレイが動かなくなる（実際に起きた）。
  ネット用は Prefab Variant（`*_Net.prefab`）にしてネット部品を足す。

### 試合（DarumaMatch）のネット対応のしくみ

- DarumaMatch は、同じ GameObject に `INetMatchDriver`（実体は `NetMatchDriver`）があるときだけ「ネットの試合」になる。無ければ今までどおり。
- NetStages の Match は最初は非表示。接続すると `NetMatch` が NetMatchDriver を付けてから表示する（DarumaMatch.Awake がそれを見る）。
- **ホスト**: 試合はいつもどおり DarumaMatch が進める。
  - 出る人は接続した人（`AddNetPlayer` / 切断で `RemoveNetPlayer`）。ボタンを押した人の途中参加・セレクトの内容は使わない。
  - キャラ・幽霊は Instantiate の直後に `NetMatchDriver.OnBodySpawned` で Spawn して全員に配る。
  - 試合の開始は `BeginNetMatch`。それまでは「開始待ち」（`IsNetWaiting`）で、時間が進まず、やられても少しして復活し、試合は終わらない。
  - 試合が終わったら、ローカル（MatchResultRelay）と同じ流れ（11/03 から）:
    「しあい しゅうりょう！」を2秒見せる → 全員でリザルト画面（ResultTowerScene）→ ホストの決定（または30秒）で全員 NetStages に戻る（開始待ち）。
    シーンの切り替えは NGO の SceneManager でホストが全員分行う（`NetSceneFlow`）。試合のたびにシーンを読み直すので、試合中のやり直しはなくした。
    結果は全員の `ResultData` に入れる（クライアントは積み木を持っていないので、タワーの積み木の色はホストから送る）。
    戻ったときのステージは `StageSwitcher.RequestStage` で同じものにする。ルールの選択も覚えておく。
  - DarumaMatch に入れていた「その場でやり直す」分岐（UpdateResult / Restart の `BeginNetMatch`）は、要らなくなったので消した（11/03。中平さんに伝える）。
    試合が終わったら `NetMatch` が `DarumaMatch.AutoReturnToSelect = false` にして、DarumaMatch が自分でシーンを読み直さないようにする。
    ホストのステージ切り替え（左右キー）も、終わったあとは SwitchTo → Restart でシーンを読み直してしまう。開発用のキーと表示は、試合が始まってから終わるまで `NetMatch.StopDevTools` が止める（2026-12-29）。
    MatchSettings の「リザルト（表彰）」を使わない設定でも、ネット対戦ではリザルト画面を通って戻る。
- **クライアント**: DarumaMatch は試合を進めない（Update/LateUpdate で何もしない）。
  届いた人・時間・結果を `NetClient〜` メソッドで入れ、同じお知らせ（Started, Finished, PlayerKO など）を出す。
  HUD（MatchHud）・カウントダウン（StartCountdownView）・カメラ（MatchCamera）・名札（MatchDebugView）は、いつもどおり DarumaMatch を読むだけで動く。
  名札・残り時間（藤原さんの `MatchDebugView`）は、部品が動き始めたときにいる人・色・ルールで1回だけ作られるので、ホスト・クライアントとも `NetMatch` が試合の始まりまで止めておく（2026-12-29。開始待ちの間は名札も残り時間も出ない）。
- 1人分の中身（状態・ストック・点数・記録・積み木数・順位・いまの体）は `NetMatchPlayer` が毎フレームまとめて送る（変わったときだけ）。
  クライアントは積み木を持っていないので、積み木の数は `MatchPlayer.NetStackCount` で受け取る。
- 時間・カウントダウンは `NetMatch` が 0.05 秒刻みで送り、クライアントは間を自分で進めて、0.15 秒以上ずれたら合わせる。
- ラグ対策（2026-11-13）: 通信の刻み（NetworkManager の TickRate）は 60（`NetworkManager.prefab` と `NetStages` の両方。ホストとクライアントで同じでないとつながらない）。
  クライアントの表示の待ちは `NetClientTuning`（NetMatch に付けた）が詰める: ホストの時刻を遅らせて映す余裕を 1 刻みにし、NetworkTransform のなめらかに追いかける処理（LerpSmoothing）を切る。
  回線が不安定でカクつくときは、`NetClientTuning` の一番上の2つの値で戻す。
  クライアントで止まった状態からスティックを倒すと、動き出すまでの時間が Console に `[ラグ計測]` と出る（`NetworkCommandSource.LogLag`）。
  これでも遅い場合の次の手は、自分のキャラだけ手元で先に動かす（クライアント予測。大きめの作業）

## 3. 作ったもの・変えたもの

### Assets/suehara/Network/（ネット専用）
| ファイル | 役割 |
|---|---|
| `NetMatch.cs` | シーンの NetworkObject（NetMatch）。接続した人ごとに NetPlayer を出す（定員4人。それ以上は見るだけ）。ルール・時間・試合の始まりと終わり・お知らせを配る。ホストは `StartMatch(rules)` で開始 |
| `NetMatchDriver.cs` / `INetMatchDriver.cs` | Match に付けてネットの試合にする部品。出したキャラ・幽霊を Spawn する |
| `NetMatchPlayer.cs` / `NetPlayer.prefab` | 接続した人ごとの1人分（PlayerObject）。NetworkCommandSource（入力）と NetMatchPlayer（中身の同期）。MatchPlayer は実行時に付ける |
| `NetEffects.cs` | NetMatch と同じ GameObject。ホストの生成予告を見た目だけの予告で出す / 割れた積み木の破片を出す |
| `NetAchievements.cs` | 実績を「した人の PC」で数える（2026-12-29）。由留部さんの `AchievementTracker` は試合を見て数えるのでホストでだけ動く。参加した人の分はその人の PC へ送り（`NetMatchPlayer.SendAchievement`）、そこで数える。開始待ちの練習は数えない |
| `NetGimmickSync.cs` | NetMatch と同じ GameObject（2026-11-09）。ホストだけが動かすギミック（ステージ19 ビリヤード・20 ルーレット。`INetGimmickState` を持つもの）の見た目をクライアントに見せる。**状態**: ホストが 0.05 秒ごとに、表示中のギミックの状態（数の並び）をまとめて送り、クライアントは 0.12 秒遅らせて前後の間を補間し、毎フレーム `ReadNetState` を呼ぶ。ギミックの見分けはシーンの中の並び（一番上は名前、その下は親からの順番）。**エフェクト・音・文字・揺れ**: ホストで `GimmickNet.Relay()` の範囲に出た `GimmickBurst.Play` / `GimmickSound.Play` / `BilliardFx.Shake` / `StageMessageUI.Show` を、そのままクライアントでも出す（エフェクトの設定は JSON で送る。材質は送らない。音は名前で探す） |
| 必殺技（2026-11-12） | ローカルと同じ動きにする。**ホスト**は必殺技をいつもどおり動かす（当たり・倒す・はじく・壊す・ゲージを使うのはホストだけ）。ネット対戦の人のボタン（L / Y）と行動ボタン（だるきんぐの詠唱の確定）は `NetworkCommandSource` が送り、Yurube さんの `SpecialInput` が `SpecialNet.NetSpecialPressed` / `NetAnyActionPressed` で読む（届いてから2フレームを過ぎた押下は捨てる）。技の区切り（発動・だるきんぐの向きの確定・いわだるの跳び上がり）で `SpecialNet.Send` が決まった値（積み木の数・位置・向き・使った積み木）をクライアントへ送る。**クライアント**は届いた知らせ（`INetSpecial.NetReceive`）で同じ必殺技の流れを動かし、カットイン・ガイド・ビーム・毒沼・隕石・聖剣などを同じように出す（`SpecialNet.IsClient` で勝負に関わる処理はしない）。ゲージ・無敵の残り時間は `NetworkDarumaCharacter` が配る。分裂弾（みだる）はネット用の積み木なのでそのまま届く。ホストで7体とも発動・知らせの送信までは確認、**クライアントの見た目は未確認** |
| `NetSpecialSync.cs` | NetMatch と同じ GameObject。`Yurube.SpecialNet` をつなぐ（ホスト: 入力の受け渡しと出来事の送信 / クライアント: 出来事の受け取り、積み木の「飛んでいるか・速さ」を `NetworkTumiki` の状態で答える） |
| `NetLobbyUI.cs` | NetStages の接続まわり。つないでいないときの中央の接続パネル（NetStages を直接開いたときの試験用。クリック操作）、切断したときの戻り（接続画面から来たときは接続画面へ）、NetSessionMenu を自動で付ける。リザルトから戻ったとき、シーンに入っている2つ目の NetworkManager を消す |
| `NetSessionMenu.cs` | NetStages でつないでいる間の表示とメニュー（2026-11-04。クリックなし）。右上にいまの試合の設定・へやばんごう・人数。Start（+）/ Tab でメニュー（見た目は中川さんの PauseMenu と同じ）: ホストの開始待ちは「試合を はじめる / モード / ストック / 時間 / へやを かいさん / とじる」、試合中とさんかは「かいさん（ぬける）/ とじる」。ホストが変えたルールは `NetMatch.SetRules` ですぐ全員に配る。開いている間はキャラの入力（NetPadKeyboardInput）と、OnGUI で描く開発用の表示（StageSwitcher・TumikiImpactModeToggle・SpawnPointDebugView・StageCameraTuner・CharacterLabUI。OnGUI はどの UI よりも上に出るため）を止める。**Yurube さんの必殺技のゲージ・カットインも OnGUI なのでメニューの上に出る**（止めると必殺技が止まるのでそのまま）。ネット対戦は時間を止められないので、試合中に開いても試合は進む |
| キャラ選択（2026-11-11） | メニュー（Start / Tab）の「キャラクター」から、だれでも自分のキャラを選べる（開始待ちの間だけ。試合中は「試合中は 変えられません」）。選ぶとその場で体が入れ替わる。選んだキャラは同じ部屋にいる間だけ覚え（`NetMatchPlayer.SavedCharacterId`）、試合のシーンに入るたびにホストへ送る。部屋に入る（ホストになる・さんかする）たびに `NetMatchPlayer.ResetChoices` であかだるに戻す（2026-11-11 から。ホストも最初からあかだるで出す）。報酬キャラ（2026-11-17 から だるまおとし。それまでは だるきんぐ）は実績をすべて解除するまで選べない（キャラクターセレクトと同じ）。**必殺技は未対応のまま**（B-03） |
| ステージ選択（2026-11-11） | メニューの「ステージ」から、だれでも遊びたいステージ（11個。ステージセレクトと同じ SelectRoster.stages）か「おまかせ」を選ぶ（開始待ちの間だけ。選んでいない人はおまかせ）。選んだものは同じ部屋にいる間だけ覚え、部屋に入るたびにおまかせへ戻す。ホストが「試合を はじめる」を押すと `NetMatch.StartWithLottery` が全員の票（おまかせはここでランダムに決める）から当たりを決め、全員の画面で抽選の演出（`NetStageLottery`。キャラクターセレクトの抽選と同じ見た目と流れ）を出し、ホストは終わったら StageSwitcher でそのステージに切り替えてから試合を始める。1人だけ・全員が同じステージなら演出なしで決める。抽選の間（`NetMatch.IsLotteryRunning`）は、ルール・キャラ・ステージを変えられず、キャラも動かない |
| `FocusInputGuard.cs` | 起動時に自動で1つ作られる（シーンをまたいで残る）。このウィンドウが選ばれていない間は `EventSystem.sendNavigationEvents` を止める（メインメニューなど EventSystem で操作する画面に、Multiplayer Play Mode の 2P の入力が届かないように）。Fader が場面を移る間に止めたものは戻さない |
| `NetStageLottery.cs` | ステージの抽選の演出（並び → 枠が巡って止まる → おまかせならめくる → 「〇〇に 決定！」）。演出の間は開発用の表示（OnGUI）を隠す（`NetSessionMenu.HideDevViews`） |
| `NetCharacterList.cs`（`Resources/NetCharacters.asset`） | 選べるキャラ（SelectRoster の並び）とネット用プレハブの対応。選べるステージの並び（`stages`）も持つ。通信ではこの並びの番号を送る。ホストは prefab をネット用に差し替えた CharacterData の複製を Entry.character に入れる（DarumaMatch はデータの prefab を出すため）。専用プレハブの無いキャラは基本のだるま |
| `Network/Characters/*_Net.prefab` | Yurube さんのキャラ7体のネット用 Variant。**メニューの「Tools → ネット対戦 → キャラのネット用プレハブを作り直す」（`Editor/NetCharacterBuilder.cs`）で作る**（DarumaCharacter_Net と同じネット部品を同じ設定で付け、DefaultNetworkPrefabs に登録し、NetCharacters.asset を作り直す）。キャラが増えた・プレハブが変わったら実行する |
| `NetSceneFlow.cs` | ネットのシーン遷移（自動で1個作られ、シーンをまたいで残る）。ホストの `Load(scene)` で全員を暗くしてから NGO で切り替え、読み終わったら明るくする。リザルトで切断したら NetStages に戻す |
| `NetResultFlow.cs` | 接続中にリザルト画面が読み込まれたら自動で付く。演出が終わったら画面自身のセレクト行きを止め（`done` / `leaving` をリフレクションで読み書き）、ホストの決定で NetStages に戻す。**ResultTowerScreen / ResultScreen のフィールド名が変わったら直す** |
| `DarumaCharacter_Net.prefab` | キャラのネット用 Variant。NetworkObject, NetworkTransform, NetworkRigidbody, NetworkDarumaCharacter, NetworkHammerView |
| `DarumaGhost_Net.prefab` | 幽霊のネット用 Variant。NetworkObject, NetworkTransform（スケール同期なし）, NetworkDarumaGhost, NetworkHammerView |
| `Tumiki_Net.prefab` | 積み木のネット用 Variant。NetworkObject（AutoObjectParentSync=OFF）, NetworkTransform（スケール同期なし）, NetworkRigidbody, NetworkTumiki |
| `NetworkCommandSource.cs` | 持ち主が `NetPadKeyboardInput` で入力を読み、変化したとき・ボタンを押したときに `SubmitRpc` でホストへ送る。ボタンは読まれるまで溜める |
| `NetPadKeyboardInput.cs` | キーボード＋ゲームパッド（`Gamepad.current`）。**`Application.isFocused` のときだけ読む** |
| `NetworkDarumaCharactar.cs`（ファイル名の綴りミス。クラス名は `NetworkDarumaCharacter`） | クライアントで DarumaCharacter と DarumaStack を止め、頭の高さを段数（NetworkVariable）で動かす |
| `NetworkHammerView.cs` | ハンマーの振りの見た目。ホストで振り始めたらクライアントで同じ振りを再生（クライアントのハンマーは ViewOnly） |
| `NetworkDarumaGhost.cs` | クライアントで DarumaGhost を止める |
| `NetworkTumiki.cs` | ホストでは `Start` で自分を Spawn。色と状態（炎 / 積まれている / ポンと出る途中）を配る。クライアントで煙・炎・ポンと出る演出。割れて消えたら NetEffects に知らせる |
| `NetStageSync.cs` | ステージ番号を配る。クライアントでは StageSwitcher と全 TumikiSpawner を止める |
| `NetConnectScreen.cs`（`suehara/NetConnectScene.unity`） | **本番の入り口**（2026-11-04）。メニューの「たたかう → オンライン」から来る。見た目はセレクト画面と同じ（同じ GameObject に藤原さんの `TitleClubRoomDressing` を付けて部室の背景）。「ホスト」→ へやばんごう・集まった人（1P〜4P）を出し（IP アドレスは 11/10 から出さない。へやばんごうが使えないときだけその知らせを出す）、A / Start で全員 NetStages へ（`NetSceneFlow.Load`）。「さんか」→ へやばんごう（4けた）か IP アドレスをキーボードで入れてつなぐ。コントローラーでは、へやばんごうを ↑↓（数字）・←→（けた）で入れる（2026-11-11。コントローラーの A で「さんか」を選ぶとこの形から始まり、キーボードで打つとキーボードの形に戻る）。NetworkManager はプレハブ（`Network/NetworkManager.prefab`。NetStages のものと同じ設定）から作る。NetStages で切断したら（NetLobbyUI・NetSceneFlow）ここに戻ってくる。切れたときのお知らせに、切れた理由（エラーコードなど）は出さない（11/10） |
| `NetRelay.cs` | インターネット越しにつなぐ（Unity Relay。2026-12-31 の試作）。匿名サインイン → 中継の席を取る → 「さんかコード」（6文字）でつなぐ。接続画面（`NetConnectScreen`）の ↑↓「つなぎ方」で LAN と切り替える（初めは LAN）。LAN のつなぎ方はそのまま。くわしくは「インターネット対戦（Unity Relay）」 |
| `NetRoom.cs` | へやばんごうで LAN の中のホストを見つける。ホストは UDP 47777（使われていれば 47778〜47780）で問い合わせを待ち、番号が合えばゲームのポートを返す（シーンをまたいで答え続け、ホストをやめたら消える）。さんかはブロードキャストとこの PC に問い合わせる。**LAN の中だけ。インターネット越しにするならここを Unity Relay の参加コードに置き換える** |

消したもの: `NetStageSpawner.cs`（NetMatch に置き換え）、`suehara/NetTestUI.cs`（NetLobbyUI に置き換え）

### 2026-12-12 の取り込み（ローカルの 11-18〜12-12 の変更）
前回の取り込み（11-18）のあとにローカルに入った仕様を、ネット対戦にも入れた。どれもホストはローカルと同じに動き、クライアントに見た目を届ける形。
| 内容 | しくみ |
|---|---|
| ダッシュ・ブリンク・スタミナ | `NetPadKeyboardInput` が R / 左Shift（押している間・素早く2回でブリンク）を読み、`NetworkCommandSource` が送る（ボタンは1バイトにまとめた）。ネット対戦の人もローカルと同じくジャンプでスタミナを使う（`IStaminaCommandSource`）。スタミナ（残り・スタミナ切れ）は `NetworkDarumaCharacter` が配り、クライアントにも足元のゲージを出す（`DashStaminaGauge` は値を読む関数でも作れるようにした）。ブリンクの軌跡は `DarumaCharacter.AnyBlinked` を見て送る |
| 体の動き（中平さんの DarumaMotion） | 積み木の段はホストで揺れた位置が NetworkTransform でそのまま届く。頭のずれ・傾きとハンマーの支点のずれを `NetworkDarumaCharacter` が配り、クライアントで同じように揺らす。幽霊の浮き揺れ（DarumaGhostMotion）は時間だけで決まるので、クライアントでも動かす |
| レベル | `NetMatchPlayer` の中身にレベルを足し、クライアントは `DarumaLevel.NetSetLevel` で入れる（頭の上の「Lv」と「LEVEL UP!」）。試合が始まって数え直した直後の1回目は表示を合わせるだけ |
| 復活したときの積み木3個 | ネット対戦のホストでも積む（`SpecialNet.InstantiateBlock` で Tumiki_Net を配ってから積む） |
| 薙ぎ払いの切り返し | `NetworkHammerView` が向き（IsReverseSweep）も送る |
| 相殺 | `NetEffects` が `DarumaHammer.Clashed` を送り、クライアントでも ClashEffectPrefab を出す（下がる動きは位置の同期で届く） |
| 撃墜の演出 | `NetEliminationSync`: 寄る・スローは試合が決まる撃墜だけ（EliminationCinematic の「最後の1人だけ」。ホストで決めて送る）。藤原さんの KoBurstVfx（ヒットストップ・やられた場所を画面に残す・爆発/稲妻/衝撃波/吹っ飛び）と即死の大爆発（KillExplosionVfx）もクライアントで出す。やられたキャラに `DarumaCharacter.NetSetElimination` で原因・向き・位置を入れてから渡す。スローを出すときは撃墜のヒットストップはかけない。打ち返しの RallyVfx は `NetEffects` から渡す |
| 必殺技の部品 | 疾風連撃の斬撃（AodaruSpecial の kNetSlash）・震脚／烈震跳撃の輪（KidaruQuake）・落石の岩（IwaRockfall。番号で置く・沈む・砕ける）・マシンガンの弾（MidaruBullet）をクライアントにも出す（見た目だけ）。キャラの部品ではないものは `SpecialNet.SendKey` で送り、`SpecialNet.Register` で名前ごとに登録した係が受け取る。藤原さんの演出（KidaruQuakeVfx・IwadaruMeteorVfx・AodaruPlasmaVfx・MidaruTriangleVfx）はこれらを探して重ねるので、クライアントでもそのまま出る |
| 分身三角形（ちえだる） | ダッシュ以外のボタンで発動（`SpecialNet.NetAnyActionExceptDashPressed`。ネット対戦でも R では発動しない）。2026-12-31: 頂点が本人・分身の位置の 1.5倍先まで伸びる（上限24m）。発動でスタミナ全回復（ホストで回復し、残りは今までどおり届く） |
| 必殺技の強化版（`UltBoost`） | 2026-12-31: 積み木10段に加えて、レベル最大が条件。強化版があるのは紅蓮乱舞（あつだる）と疾風連撃（だるクール。斬撃の大きさ2倍・速さ1.5倍・飛距離無限・壁や障害物をすり抜ける。`kNetSlash` の6つ目の値で強化版かを送る）。クライアントは届いた段数とレベルで虹色を出す |
| チーム戦の色 | 色の決め方（DarumaMatch.ColorFor・GameModelSettings.BandColorOf・リザルトの頭）が `MatchSetup.Rules.teams` を読むので、ネット対戦の間はネットのルールを入れる（`NetMatch.ApplyRules`。切断したら `NetSceneFlow` が `NetMatch.RestoreLocalRules` でつなぐ前の値に戻す）。開始待ちの間にチーム・チーム戦を変えたら、色を変えて体を出し直す（頭のモデル・鉢巻の色は体を出すときに決まるため） |
| 木の積み木・頭のモデル | クライアントの積み木は TumikiBlock を止めていて TumikiBlock.All に入らないので、`GameModelSwapper.NetBlocks` で渡して木のモデルにする。木を染める色の持ち主（何P）は `NetworkTumiki` が配る（`GameModelSwapper.NetOwnerOf`）。頭は、ネット対戦の試合ではプレイヤーにつながってから付ける（名前から探して木の色で先に付けない）。割れた破片の色もホストと同じ色を送る |
| キャラ・ステージを選ぶ画面 | 顔写真をプレイヤーの色のモデルに（キャラクターセレクトと同じ）。8人になったので、行ではなく列を増やす |
| だるまおとし | `Darumaotoshi_Net.prefab` を作り、DefaultNetworkPrefabs・NetCharacters.asset に入れた（NetCharacterBuilder）。「必殺技・パッシブは作ったときからネット対応」と書いていたのは誤りで、クライアント側の見た目が未対応だった（2026-12-29 に対応。次の節） |
| NetStages | AllStages から作り直した（氷の改造・麻雀・こたつ・防波堤・ステージ25 書き初めの半紙・26 縁側のねずみ花火 など） |
| 名前の確認 | **`Tools → ネット対戦 → 他の人のスクリプトの名前を確かめる`**（`Editor/NetReflectionCheck.cs`）。ネット対戦が読んでいる、ほかの人のスクリプトの private な名前（フィールド・メソッド）が今もあるかを確かめる。ローカルの変更を取り込んだら実行する |

### 2026-12-29 だるまおとしのクライアント側
ホストは「発動した」しか送っておらず、クライアントでは「狙い中」のまま終わらなかった（次の必殺技からカットインが出ない・ゲージの上の表示が「AIM 0.0s」のまま・足元の光が消えない）。
突進の演出と、二段抜きの頭の上の丸も出ていなかった。
| 内容 | しくみ |
|---|---|
| 必殺技「だるま疾走」（`DarumaotoshiSpecial`） | ホストが区切り（狙い始めた・突進した・終わった）ごとに、そのときの体の位置と残りの効果時間を送る。クライアントは体を動かさず、状態だけを同じ順に進める。体の位置は少し遅れて映るので、体がその場所に着いてから切り替える（着いたと分からなくても、届いて 0.2 秒で切り替える）。残り時間は区切りごとにホストに合わせ直す（カットインで時間が止まる長さは PC ごとに違うことがあり、自分で数えるだけだと先に終わってしまう）。終わりが届かなくても、残り時間が過ぎて3秒で自分で終わる。途中から見始めた人には、次の区切りからカットインなしで出る |
| 突進の演出（藤原さんの `DarumaotoshiDashVfx`） | 必殺技の状態を読んで出しているので、状態が届けばそのまま出る。足したのは2つ: 積んでいる積み木も光らせる（クライアントの積み木は体の子になっていない。`SpecialNet.StackBlocks` がクライアントでも積んでいる積み木を返すようにした。探すのは `NetSpecialSync`）、命中の閃光（`NetEffects` がハンマーの命中と一緒に渡す） |
| 二段抜き（`DarumaotoshiPassive`） | ホストがスタックの数と、2段目を抜いた場所を送る。クライアントは頭の上の丸と輪だけを出す。途中から見始めた人には、次に数が変わるまで 0 に見える |

### 2026-12-29 気になる所をまとめて直した
ローカルと見比べながらネット対戦をひととおり調べて、見つけた不具合とローカルとの違いを直した。**通信の中身が変わったので、全員を同じ版にしてから遊ぶ**。
| 直したこと | 前の様子 → しくみ |
|---|---|
| 矢印キーでステージが変わる | ホストがキーボードの左右の矢印キーで動くと、試合中でもステージが切り替わって全員が出し直しになった。開発用の表示（出現位置の S1〜S4・生成エリアの緑の床・左下の文字）も試合中に出ていた。ローカルではセレクトから始めた試合（`DarumaMatch.IsConfigured`）だと止まるが、ネット対戦の試合は IsConfigured にならないため → `NetMatch.StopDevTools` が、試合中と接続画面から来たときは止める（左右キー・M・F2・出現位置の表示。使えるかは `NetMatch.DevToolsAllowed`） |
| 復活した直後の無敵 | 1.5 秒だった（ローカルは 2 秒。これも IsConfigured のため）→ ネット対戦でも MatchSettings の値を使う |
| ギミックの始まり | 開始待ちの間に割れた氷・進んだ塀などがそのまま試合に残り、カウントダウン中も動いていた → 試合が始まるときにステージをしまって出し直し（`NetMatch.ResetStage`。ホスト・クライアントとも）、時刻の始まり（`GimmickClock.NetStartTime`）をカウントダウンの終わりに合わせる。撃墜のスローの間はギミックも一緒に遅くなる |
| 操作できない間に押したボタン | カウントダウン・復活待ちの間に押したボタンが残っていて、動けるようになった瞬間に出た → 読まれないまま2フレーム過ぎた押下は捨てる（`NetworkCommandSource`） |
| 実績 | 全員の分がホストの記録に入り（負けても「勝ち」）、参加した人の PC ではほとんど数えられなかった → した人の PC で数える（`NetAchievements`） |
| 幽霊の出現・復活の魂 | クライアントに出なかった → `NetworkDarumaGhost.AppearRpc`・`NetMatch.ReviveTravelRpc` |
| 積み木の見た目 | 撃った人の色の炎と輪郭・ひび・積んだ積み木の点滅・書き初めの墨の線が、クライアントに出なかった（違っていた）→ 撃った人・ひびの段などを `NetworkTumiki` が配る |
| 相殺で止まったハンマーの形 | クライアントでは出なかった → 止まった角度を送って構える（`DarumaHammer.PlayClashVisual`） |
| 5人目 | 見るだけのままで、だれかが抜けても入れなかった → 空いたら来た順に入る。右上に「まんいん：あきを まっています」 |
| 抽選の間に人が抜けた | 出る人がいない・1チームだけになっても試合が始まった → 始めずに開始待ちへ戻る。抽選の間のキャラの変更も受け付けない |
| 途中から入った人 | 試合中は BGM が鳴らなかった → 鳴らす。リザルトの間に入ると見本の結果が出た → 待ってもらう画面を出す（`NetResultFlow.HasNetResult`） |
| 使えない案内 | リザルトで参加した人にも「A：つぎへ」が出ていた → 「ホストが すすめるのを まっています」。試合中の「Select：キャラクターセレクトに戻る」は消す |
| 画面下の枠の並び | 観戦から戻った人の枠が右端に付いた → 番号の順に並べる |
| Rスティック押し込み | 開始待ちの「試合を はじめる」と、必殺技の強化のデバッグ（`UltBoostDebug`）が同時に働いた → ネット対戦のデバッグは、試合が始まってから、ホスト自身のキャラだけ |
| 再生し直したとき | 再生のたびにスクリプトを読み直さない設定なので、前の再生の値（接続画面から来たか・選んだルールなど）が残った → 再生のたびに戻す（`ResetStatics`） |
| 麻雀のお知らせ | ポンのあとの「ボタンを押して落とせ！」が、ボタンを押しても、参加した人の画面だけ最大6秒ほど残った → 途中で消したことも配る（`GimmickNet.MessageHidden` → `NetGimmickSync` → `StageMessageUI.HideText`） |
| ねずみ花火の弾の輪 | 火を持っている人の弾に付く輪と火花が、参加した人の画面では弾から 1〜1.5m ずれた → 画面に見えている積み木（`NetworkTumiki.ClientBlocks`）に合わせる |
| 時間切れの終わり方 | 参加した人の画面だけ時間が止まらず（撃墜で終わったときは止まる）、残り時間が「0:01」のまま止まることもあった → ホストと同じく止めて（`DarumaMatch.NetClientFinish`）、残り時間もホストの最後の値に合わせる |

### 2026-12-31 の取り込み（ステージの見た目だけ）
Stage18・19・20・23・24、DebugStage21・22 の背景と、台・ギミックの見た目が変わったので、NetStages を AllStages から作り直した。ネット用のスクリプトとプレハブは変えていない。
- ホスト1人で接続し、Stage18・Stage24・DebugStage21 への切り替えまでエラーなし。
- クライアント側の見た目と動きは未確認。
- 同じ日に、Stage22・23 と DebugStage22 の見た目の手直しを入れて、もう一度作り直した。このあとの接続の確認はしていない。

### Assets/suehara/（テスト用）
- `NetStages.unity`: AllStages の複製（2026-12-31 に作り直し。ステージ98個）。Match（DarumaMatch）は非表示で置いておき、接続したら NetMatch が表示する。
  Match のキャラ・幽霊・積み木は `*_Net` を設定済み。TumikiSpawner（全90個）の積み木も `Tumiki_Net`。
  UnityTransport の切断判定は 10 秒（DisconnectTimeoutMS）。
  **AllStages にステージや設定が足されたら、メニューの「Tools → ネット対戦 → NetStages を AllStages から作り直す」で取り込む**
  （`suehara/Editor/NetStagesBuilder.cs`）。中身を AllStages で置き換えてから、今の NetStages にあるネット用のルート
  （NetworkManager・NetLobbyUI・NetStageSync・NetMatch。AllStages に無い名前のルート）を写し、Match を非表示にし、
  積み木・キャラ・幽霊のプレハブへの参照を `*_Net` に差し替える。シーンの GUID・ビルド設定はそのまま。
  NetStages だけに入れた、ネット用のルート以外の変更は消えるので、そういう変更は AllStages か、ネット用のルートの中に入れる。
- `net test.unity`, `Net Cube.prefab`, `NetCubeMover.cs`: 最初の接続テストの名残。

### 他の人のスクリプトに足したもの（どれも `ネット対戦用(suehara)` の目印付き。ローカルの動きは変わらない）
| ファイル（作成者） | 追加 |
|---|---|
| `Nakahira/Player/Scripts/DarumaMatch.cs`（中平さん） | ネットの試合の分岐（上の「しくみ」）。`NetRespawnPlayer`（2026-11-11。ユーザー了承済み。開始待ちの間にキャラを変えた人の体を出し直す）。`IsNetworked` / `IsNetClient` / `IsNetWaiting`、`SetNetRules`、`AddNetPlayer` / `RemoveNetPlayer` / `BeginNetMatch`、`NetClient〜`。試合中に相手が抜けて1人になったら残った人の勝ち（ストック・ゴースト）。その場でやり直す分岐は 11/03 に消した |
| `Fujihara/Script/Game/MatchPlayer.cs`（藤原さん） | `NetStackCount`、`ResetForMatch`（再戦）、`NetApply` / `NetSetBody`（クライアントで値を入れる） |
| `Nakahira/Player/Scripts/DarumaHammer.cs`（中平さん） | `ViewOnly`, `PlayVisual(bool shot)`（前回） |
| `Nakagawa/Scripts/Stage/StageSwitcher.cs`（中川さん） | `SwitchStarting` / `StageApplied(int)` / `StageCount` / `ShowStage(int)`（前回） |
| `Nakagawa/Scripts/Gimmicks/Common/GimmickClock.cs`（新規）（中川さんのフォルダ） | 共有の時計。接続中はサーバー時間に寄せる。`IsNetClient` を追加 |
| `Nakagawa/Scripts/GimmickUtil.cs`（中川さん） | ネットのクライアントでは影響を受けるものを見つけない（ギミックがクライアントの積み木・キャラを動かさない。ワープがクライアントのキャラの Kinematic を外す不具合の対策） |
| `RisingWallGimmick` / `TurntableGimmick` / `FanGimmick` / `MovingFloorGimmick`（中川さん） | GimmickClock で時間を進め、高さ・角度・位置を時間から決める。時計を合わせて一度に動いたときは乗っているものを運ばない |
| `Nakagawa/Scripts/Spawn/TumikiSpawnWarning.cs`（中川さん） | 見た目だけの予告 `CreateView`（時間が来ても生成しない） |
| `Nakagawa/Scripts/Gimmicks/Common/GimmickNet.cs`（新規）（中川さんのフォルダ。2026-11-09、ユーザー了承済み） | `INetGimmickState`（ホストで `WriteNetState`、クライアントで `ReadNetState`）、`GimmickNetState`（数の並び。番号・フラグは補間しない）、`GimmickNet.Relay()` / `Mute()` / `RelayOrMute()` |
| `GimmickBurst` / `GimmickSound` / `BilliardFx.Shake` / `StageMessageUI.Show`（中川さん） | 先頭に2行: `Mute()` の範囲なら出さない、`Relay()` の範囲ならクライアントへ送る |
| ステージ19: `BilliardBall` / `BilliardCue` / `BilliardTable` / `BilliardTiltGimmick` / `BilliardShuffleGimmick` / `BilliardFountainGimmick` / `BilliardPocketGimmick`（中川さん） | ホストの処理に `Relay()`。`INetGimmickState` で、玉（位置・転がる向き・大きさ・表示・軌跡）、キュー（構え・突く動き・狙いのガイド。クライアントでは動きを進めない）、玉が出る場所の印、傾き（経過時間・向き）、入れ替えの予告（入れ替えはホストだけ）、噴出のポケットの光を受け取る。`FindTable()`（クライアントで自分の台を探す） |
| ステージ20: `RouletteGame` / `RouletteWheel` / `RouletteBall` / `RouletteBet` / `RouletteWeightRain` / `RouletteTumikiRain`（中川さん） | ホストの処理に `Relay()`。`INetGimmickState` で、ディーラーの手・電飾・音の進み、盤の角度（cos・sin で送る）・ポケットの予告と奈落（当たり判定も作り直す）、球、賭けた色と判定（置くときは `Mute()`）、重り・影、積み木の雨の輪を受け取る。降ってくる・噴き出す積み木は `Tumiki_Net` なので別に届く |
| `Yurube/Script/SpecialNet.cs`（新規）と必殺技まわり（Yurube さん。2026-11-12、ユーザー了承済み） | `SpecialNet`（入口。通信は知らない）・`INetSpecial`。`SpecialInput`: ネット対戦の人のボタンを `SpecialNet` から読む。7体の `*Special`: 区切りで `Send`、`NetReceive` でクライアントの見た目、勝負に関わる処理は `IsClient` で止める（だるきんぐ: 斬撃の即死・自動確定 / いわだる: 即死・積み木の破壊・跳ぶ・体の一時停止と位置の戻し / あおだる: `AodaruSixArms` のはじき）。`AkadaruShotTrail`: 飛んでいるか・速さ・向きを `SpecialNet` から読む。`KidaruWheelVisual`: クライアントでは動いた分から速さを出す |
| `Fujihara/Script/Common/MenuInput.cs`（藤原さん。2026-11-11、ユーザー了承済み） | 入力を読む関数すべての先頭で、このウィンドウが選ばれていなければ何も押されていないことにする（`Application.isFocused`）。Multiplayer Play Mode で 2P の入力がメインのエディターのメニュー（メインメニュー・接続画面など）にも届いていたため |
| `Fujihara/Scene/MenuScene.unity`（藤原さん。了承済み） | MainMenu の `onlineSceneName` に `NetConnectScene` を入れた（この1か所だけ） |
| `Nakahira/Player/Scripts/DarumaCharacter.cs`（中平さん。2026-12-12） | ダッシュの部分（末原の追加）に `IsStaminaExhausted`・`AnyBlinked`、ジャンプのスタミナにネット対戦の人（`IStaminaCommandSource`）。`NetSetElimination`（クライアントの撃墜の演出用） |
| `Nakahira/Player/Scripts/DarumaMatch.cs`（中平さん。2026-12-12） | 復活したときの積み木（末原の追加）を、ネット対戦のホストでも積む |
| `Nakahira/Player/Scripts/Motion/DarumaGhostMotion.cs`（中平さん。2026-12-12） | ネット対戦のクライアントでも幽霊の浮き揺れを動かす |
| `Fujihara/Script/Game/GameModelSwapper.cs`（藤原さん。2026-12-12） | `NetBlocks`・`NetOwnerOf`。ネット対戦の試合では、名前から頭を探して木の色で付けない |
| `Fujihara/Script/Game/MatchPlayer.cs`（藤原さん。2026-12-12） | `NetSetColor`（開始待ちにチームを変えたとき） |
| `Fujihara/Script/Game/Vfx/KillExplosionVfx.cs`（藤原さん。2026-12-12） | `NetExplode`（クライアントの即死の大爆発） |
| `Yurube/Level/DarumaLevel.cs`（由留部さん。2026-12-12） | `NetSetLevel` |
| `Yurube/Script/SpecialNet.cs`・`SpecialInput.cs`・`AodaruSpecial.cs`（由留部さん。2026-12-12） | `SendKey`・`Register`・`NetAnyActionExceptDashPressed`。分身三角形はネット対戦でもダッシュ（R）を除く。疾風連撃の斬撃をクライアントへ知らせる |
| `Yurube/Script/SpecialNet.cs`（由留部さん。2026-12-29） | `NetStackBlocks`。クライアントの `StackBlocks` は、ホストから届いた積み木の中から、その人が積んでいるものを返す（前は空だった）。ローカル・ホストは今までどおり |
| `Fujihara/Script/Game/Vfx/DarumaotoshiDashVfx.cs`（藤原さん。2026-12-29） | クライアントで、積んでいる積み木も光らせる。命中の知らせが突進の始まりより先に届いても閃光を出す |
| `Nakagawa/Scripts/UI/MatchHud.cs`（中川さん。2026-12-29） | 開始待ちの間にキャラ・チームが変わった人の、画面下の枠を作り直す（名前・顔・色は枠を作るときに決まるため）。枠を番号の順に並べ直す。どちらも `IsNetworked` のときだけ通る |
| `Nakagawa/Scripts/Gimmicks/Common/GimmickClock.cs`（中川さんのフォルダ。2026-12-29） | `NetStartTime`（共有の時刻の始まり）。`IsHeld` を、ネット対戦のカウントダウン中と、クライアントの試合終了後も true にする |
| `Nakagawa/Scripts/TurntableGimmick.cs`・`FanGimmick.cs`（中川さん。2026-12-29） | 有効になったとき、ホストと共有する時刻の向き・位置にすぐ合わせる（`OnEnable`。つないでいないときは何もしない） |
| `Nakagawa/Scripts/Gimmicks/Ink/InkTrailGimmick.cs`・`Nakagawa/Scripts/Outline/PlayerOutlines.cs`（中川さん。2026-12-29） | クライアントで、ホストから届いた積み木（`NetworkTumiki.ClientBlocks`）にも墨の線・輪郭を付ける |
| `Nakahira/Player/Scripts/DarumaMatch.cs`（中平さん。2026-12-29） | 幽霊の出現を全員に知らせる（`INetMatchDriver.OnGhostAppearing`）。復活した直後の無敵を、ネット対戦でもセレクトから始めた試合と同じ長さにする。クライアントでも、試合が終わったら時間を止める（`NetClientFinish`。シーンが変わるときに、今までの `OnDestroy` が戻す） |
| `Nakahira/Player/Scripts/DarumaHammer.cs`（中平さん。2026-12-29） | `PlayClashVisual`（クライアントで、相殺で止まったハンマーの形を出す） |
| `Fujihara/Script/Audio/MatchAudio.cs`（藤原さん。2026-12-29） | `StartBgmMidMatch`（試合中に入ってきた人の BGM） |
| `Yurube/Achievements/AchievementTracker.cs`（由留部さん。2026-12-29） | 数える前に `NetAchievements` へ渡す（参加した人の分は、その人の PC で数える）。ネット対戦では、打ち返しの撃墜を人が相手でも数える。ローカルは今までどおり |
| `Nakagawa/Scripts/UI/StageMessageUI.cs`・`Nakagawa/Scripts/Gimmicks/Common/GimmickNet.cs`（中川さん。2026-12-29） | お知らせを途中で消したこと（`Hide`）を `GimmickNet.MessageHidden` で知らせる。クライアントで同じ文章のお知らせを消す `HideText`。ローカルでは知らせ先が空なので何もしない |
| `Nakagawa/Scripts/Gimmicks/Hanabi/NezumiHanabiGimmick.cs`（中川さん。2026-12-29） | `FindNetHolderShots`（クライアントで、火を持っている人の弾の輪と火花を、画面に見えている弾に合わせる）。`ReadNetState` からだけ呼ぶ |
| `ProjectSettings/EditorBuildSettings.asset` | `suehara/NetConnectScene.unity` を追加 |
| `Assets/DefaultNetworkPrefabs.asset` | Net Cube, Tumiki_Net, DarumaCharacter_Net, DarumaGhost_Net, NetPlayer の5件 |

## 4. 動作確認の状況

- ホスト側（Unity MCP で確認、エラーなし）:
  - 接続 → キャラが出る / ルールを選んで試合開始 → カウントダウン → やられてストックが減る → 時間切れで終了 → 自動でやり直し
  - ゴーストで幽霊が出る（入力もつながる）/ ステージ切り替えで全員出し直し
  - 回転台・扇風機・移動床がローカルでも今までどおり動く
  - 「ホストをやめる」でシーンを読み直して最初の画面に戻る / 届かない IP に参加すると約10秒で理由を出して戻る
- ローカル（AllStages）: エラーなし、今までどおり（試合のネット対応を入れたあとに確認）。
- クライアント側（2026-11-03、Multiplayer Play Mode の Player 2）:
  - 接続 → 試合開始 → 時間切れ → 自動でやり直しまで通った
  - 不具合1: やり直しても「タイムアップ！/しょうしゃ」が残る（ホストも同じ）。その場でやり直していたのが原因
    → ローカルと同じ「試合 → リザルト → 戻る（シーンを読み直す）」の流れにして解決。
    `MatchDebugView`（藤原さん）に入れていた追加（名札の二重防止・結果を消す）は要らなくなったので元に戻した（今は藤原さんのオリジナルのまま）
  - 試合 → リザルト → NetStages → もう一度試合、の流れを Player 2 と確認済み（11/03）
  - 直した不具合2: クライアントに、見えるのに乗れない・触れない積み木ができる。
    接続前にクライアントのステージが出していた生成予告が、接続後にクライアントだけで積み木を作っていた
    → `NetStageSync` で接続時に予告も消す。`NetworkTumiki` はクライアントで作られた積み木を消して警告を出す（他の出どころの検出も兼ねる）
  - 残りの項目（HUD のストック・積み木数、カメラ、やられて復活、幽霊、ギミック、切断）も問題なし（ユーザーが目で確認）
- ホストのまま再生を止めると、NGO の終了処理で NullReferenceException が2件出る（パッケージ内。先に Shutdown してから止めると出ない）。
- リザルト画面で、テクスチャが消えて水色になる部分が出たことが1回ある（どちらの画面かは不明。次の確認では出なかった）。また出たら画面と場所を記録する。
- 2026-11-04: NetStages を作り直したあと、ホストで接続 → 試合開始 → 積み木の生成（ネットワークに乗っている）→ 新しく入ったステージ（DebugStage50）への切り替えまでエラーなし。
  クライアント側は作り直したあと未確認（シーン内の NetworkObject の識別番号は計算し直してある）。
- 2026-11-04: 接続画面（NetConnectScene）。メニュー → オンライン → ホスト / さんか（へやばんごう・IP アドレス）→ 全員で NetStages へ →
  ホストをやめる・切断で接続画面に戻る、まで問題なし（ユーザーが確認）。移る途中でホストが止まったときも接続画面に戻る。
- 2026-11-09: PC 2台のエディター同士でつながった（ファイアウォールを直したあと）。
- 2026-11-09 直した不具合: クライアントだけ、部屋に入って最初の試合で操作できない（抜けて入り直すと操作できる）。
  接続画面から全員で NetStages へ移るとき、ホストが読み込みの途中で参加者の NetPlayer を出していたため、クライアントでは読み込み中の前のシーンと一緒に消えていた。
  → `NetMatch` は、ホスト自身の分だけすぐ出し、ほかの人は `SceneManager.OnLoadComplete`（その人が読み終えた）で出す。ユーザーが2台で確認済み。
- 2026-11-11 直した不具合: 全員で NetStages へ移ったあと、クライアントの画面でホストのキャラが見えない（積んだ積み木だけ見える）・カメラがホストを映さない。
  ホスト自身の NetPlayer とキャラも、クライアントが読み込んでいる途中に出していたため（上と同じ理由）。
  → ほかの人と一緒に移ってきたときは、ホストの分も含めて全員が読み終えてから（`SceneManager.OnLoadEventCompleted`）まとめて出す（20秒待っても来なければ待たずに出す）。
  **シーンを移る途中にホストが出した NetworkObject は、クライアントで消えることがある**。読み込み中に積み木の生成などで出したものも同じことが起きうる（未確認）。
- MCP で試すときの注意: `Tumiki_Net` を Instantiate してすぐキャラに積むと、Spawn のときに NetworkRigidbody が物理を有効に戻し、積まれたまま落ちて奈落の高さで消える（キャラの積み木に壊れた積み木が残り、エラーが出る）。1フレーム待って Spawn されてから積む。実際の試合では起きない。
- Unity MCP は MPPM の 2P のエディターを一覧に出すことがあるが、宛先に指定してもメインのエディターに届く（2P は MCP から動かせない）。
- 2026-11-09: ステージ19・20 のネット対応。ホストで動かして、全部品の状態の書き出しと読み込みの数が合うこと、
  キューで突く・球が止まるときのエフェクト・音・文字・揺れがクライアントへ送る流れに乗ることを確認（エラーなし）。
  2026-11-10: PC 2台でクライアント側の見た目も問題なし（ユーザーが確認）。

- 2026-12-12: ローカルの変更の取り込みのあと、ホストで（Unity MCP）: 接続 → 試合開始 → やられて復活（Tumiki_Net 3個が配られて積まれる）→
  ダッシュ・ブリンクでスタミナが減ってスタミナ切れになり、足元のゲージが出る → 震脚の輪・落石の岩・マシンガンの弾・レベルの送信、までエラーなし。
  `Tools → ネット対戦 → 他の人のスクリプトの名前を確かめる` で、読んでいる名前はすべてあった。ローカル（AllStages・CPU 4人）も今までどおりエラーなし。
  **クライアント側の見た目は未確認**（MPPM の 2P は MCP から動かせない）。確かめること: R / 左Shift のダッシュ・2回押しのブリンクとゲージ、頭とハンマーの揺れ、
  幽霊の浮き揺れ、Lv の表示、切り返し・相殺、撃墜の演出（最後の1人だけ寄る）、疾風連撃の斬撃・震脚の輪・落石の岩・マシンガンの弾、
  木の積み木と色、チーム戦の色、だるまおとし、分身三角形が R で発動しないこと
- 2026-12-29: だるまおとしのクライアント側（Unity MCP。エディター1つで確認）。
  **エディター1つでクライアント側を確かめるやり方**: `NetworkTransport` を継承した確認用の部品（`Send` で送る中身と時刻を記録し、`PollEvent` で記録を返す）を
  RunCommand で作って NetworkManager に付け替える。先にホストとして試合をして記録し、同じエディターで今度はクライアントとして記録を流し込む（プロジェクトには何も残していない）。
  - 条件: 2人ともだるまおとしで技が重なる・ホストのカットインだけ5秒長い。技の区切り40個がホストと同じ順に出て、遅れは最大 59 ミリ秒、残り時間の差は 0.06 秒以内、終わりもそろった。
    遅れのばらつき（30〜90 ミリ秒）と取りこぼし（3%）を入れても、区切りはすべて出て、遅れは最大 195 ミリ秒
  - 狙いの道・突進の光・命中の閃光・二段抜きの丸と輪が出て、終わったあとに残らない。途中から見始めたとき・終わりが届かないとき・技の最中に切断したときもエラーなし
  - ローカル（AllStages・人1人と CPU 3人）: 人と CPU の必殺技・二段抜きが今までどおり動き、警告・エラーなし
  - **PC 2台（または MPPM の 2P）で実際につないだ確認はまだ**。見る所: 相手のだるまおとしの突進の光と狙いの道、頭の上の丸、技のあとのゲージの表示、2回目の必殺技でもカットインが出ること
- 2026-12-29: 開始待ちにキャラ・チームを変えたときの画面下の枠（上と同じやり方で、エディター1つで確認）。
  - キャラを続けて変える・チーム戦と個人戦を切り替える・チームを変える・観戦に出て戻る、のあとに試合を始めて、ホスト・クライアントとも
    枠の名前・顔・色が今のキャラ・チームと合い、前の枠が残らないこと。エラーなし
  - ローカル（AllStages・人1人と CPU 3人。個人戦とチーム戦）: 枠は作り直されず、今までどおり
  - **PC 2台（または MPPM の 2P）で実際につないだ確認はまだ**
- 2026-12-29: 頭の上の名札（上と同じやり方で、エディター1つで確認）。直す前は、ホストが先に1人で試合のシーンに入ると、あとから来た人の名札が出ず、
  ホスト自身の名札もチームの色にならなかった。試合中に入ってきた人の画面では名札が作られない作りで（コードから。直す前の画面では見ていない）、「時間 なし」でも仮のルールの「60:00」が出たままだった。
  - ホストが先に入ってあとから 2P・試合中に 2P・接続画面で2人つないでから全員で移る、の3つの入り方で、名札が出ている人の数・色と合うこと
    （1つ目と2つ目はクライアント側も）。チーム・キャラを変えたあと、観戦に出て戻ったあとも合う
  - 残り時間は、時間制限があるときだけ出る。試合の終わりの「タイムアップ！」はホスト・クライアントとも出る。リザルトから戻った2試合目の名札も合う（ホスト）
  - ローカルのファイルは変えていない（`NetMatch.cs` だけ。AllStages に NetMatch はない）
  - **PC 2台（または MPPM の 2P）で実際につないだ確認はまだ**

- 2026-12-29: 気になる所をまとめて直した分（上と同じやり方で、エディター1つで確認。ホストとクライアントを順に動かして見比べた）
  - ギミック: 氷・塀・回る床・扇風機が、開始待ちに動いたあとも最初の状態から始まり、カウントダウン中は止まっている（ホスト・クライアント）。
    ステージ18〜22・24〜26 と DebugStage21・22 は、しまって出し直すと最初の状態に戻る（ホスト。ビリヤードの玉は模様の向きだけ変わる）
  - 見た目: 幽霊の出現・復活の魂・相殺の形・炎の色・ひび・点滅・輪郭・墨の線が、ホストとクライアントで同じ
  - ステージ22（麻雀）・26（ねずみ花火）: ポンのお知らせがボタンを押すとホスト・クライアントの両方で消える。点火・受け渡し・足元の輪・予告の柱・爆発・持っている人がやられたときが、クライアントでは約 0.15 秒遅れで同じに見える。弾の輪は弾に重なる
  - 進行: 5人目が空いた所に入る・抽選の間に人が抜けると始まらない・試合中に入った人の BGM と待機・リザルトの間に入った人の画面と、次の試合への参加
  - 終わり方: 撃墜でも時間切れでも、クライアントの時間がホストと同じく止まり、リザルトで戻って、2試合目は普通に進む。終わりの表示の間に来た人も、待つ画面のあと次の試合に出られる
  - リザルトから試合のシーンに戻るとき、参加した人の画面はホストより長く暗い（NGO は、ホストが読み終えてから参加した人に読ませる。エディターでホスト約4秒・参加した人約8秒）。全員が読み終えるまでキャラを出さず、準備完了がそろうまで始められないので、置いていかれることはない
  - 実績: 2P が勝つ試合とチーム戦で、それぞれの PC に自分の分だけが入る。開始待ちの練習は数えない
  - 開発用のキーと表示: 直接開いた流れ（ホスト・クライアント）と接続画面から来た流れ（ホスト）で、試合中は止まる。止めたままでも抽選のステージの切り替えは動く。復活した直後の無敵は 2.00 秒
  - ローカル（AllStages・人1人と CPU）: 実績・HUD・BGM・相殺・幽霊の出現・墨の線・輪郭・回る床・扇風機・無敵・麻雀のお知らせ・ねずみ花火・時間切れと撃墜の終わり方が今までどおりで、エラーなし。直接再生したときの開発用の表示も今までどおり出る
  - **PC 2台（または MPPM の 2P）で実際につないだ確認はまだ**。見る所: 回る床・塀がホストと同じ動きで始まるか、試合の途中で入る・抜ける、
    リザルトから戻って2試合目、参加した人の PC に実績が入るか

### テストのしかた
本番の流れ: MenuScene から再生 →「たたかう → オンライン」→ ホストは「ホスト」、参加する人は「さんか」でホストの画面のへやばんごうを入れる → ホストが A / Start で試合のシーンへ →
ホストが Start（+ / Tab）のメニューでルールを選んで「試合を はじめる」（かいさん・ぬけるもこのメニュー）。

NetStages を直接開いて試すとき:
1. NetStages を開いて再生 → 画面中央の「ホストになる」
2. Multiplayer Play Mode の Player 2 で、IP に `127.0.0.1` を入れて「参加」
   （別の PC からはホストの左上に出る IP を入れる。初回は Windows のファイアウォールの許可が出る）
3. ホストが Start（+ / Tab）でメニューを開き、モード・ストック・時間を選んで「試合を はじめる」（開始待ちのときだけ。試合が終わったらリザルトのあと、ホストの画面で決定（Enter など）すると戻ってくる）
4. 操作する側のウィンドウをクリックしてから操作（入力はフォーカス中の画面だけ）
5. ステージ切り替えはホストの左右キー（試合が始まるまでの間だけ。接続画面から来たときは使えないので、メニューの「ステージ」で選ぶ。2026-12-29 から）
6. ビルドでは `-nethost` でホスト、`-netclient <IP>` で参加して始められる
7. 実績は PC ごとの本物の記録に入る（テストの試合でも解除される）。同じ PC で MPPM の 2P や exe を2つ動かすと、同じ記録を使うので、あとから保存したほうだけが残る。
   記録を変えたくないときは、先に `AchievementManager.SetStorage("別の名前", true)` を呼んでから試す

### 注意
- **全員を同じ版にしてから遊ぶ**（同じコミット・同じ exe）。版が違ってもつながることがあり、そのときは動きがおかしくなる。
- Unity のウィンドウが裏にあると、Windows 版ではコンパイルが始まらないことがある（MCP から編集した後はユーザーに Unity をクリックしてもらう）。
- `DefaultNetworkPrefabs.asset` に NetworkObject のない `DarumaCharacter.prefab` のエントリが紛れ込んだことが2回あった。再生時に「missing a NetworkObject」の警告が出たら外す。
- **PC 2台でエディター同士だとつながらない（ビルドの exe ならつながる）とき**: ホストにする PC の Windows ファイアウォールで、Unity エディター（例: 「Unity 6000.6.3f1 Editor」）の受信が「パブリック」でブロックになっている（2026-11-06 に確認。ネットワークの種類がパブリックのとき）。
  exe は別の規則で許可されているのでつながる。ブロックの規則は許可より優先される。
  「アプリまたは機能を許可」の画面のチェックは、許可かブロックかを見分けられない（チェックが入っていてもブロックのことがある）。
  直し方（管理者の権限が必要。2026-11-09 に PC 2台のエディター同士でつながるのを確認）:
  1. 「セキュリティが強化された Windows Defender ファイアウォール」→「受信の規則」で、赤い丸（ブロック）の「Unity 6000.6.3f1 Editor」を無効にする（今のネットワークの種類のもの）。
  2. 許可の規則を追加する。管理者の PowerShell で
     `New-NetFirewallRule -DisplayName "Unity 6000.6.3f1 Editor (Allow Public)" -Direction Inbound -Program "C:\Program Files\Unity\Hub\Editor\6000.6.3f1\Editor\Unity.exe" -Action Allow -Profile Public,Private`
  ホストにする PC ごとに必要（参加するだけの PC は変えなくてよい）。変えられない PC では、ホストは exe で立てる。
- エディタで再生すると `TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset` が変わることがある。コミットに入れずに元に戻す。
- MCP の撮影（screenshot）のあと、エディタが一時停止したままになることがあった（エラーではない）。止まっていたら再生を続ける。
- **MCP からビルドすると、その間 Unity と MCP が止まる**。さらに URP の設定・ProjectSettings・TextMesh Pro のフォント・`Assets/Resources/PerformanceTestRun*.json` が変わるので、コミットに入れずに元に戻す。

## 5. まだ同期していないもの（既知の穴）

- 2026-12-12 の取り込みで残したもの
  - 打ち返しの無敵（`m_returnInvincibleTimer`）はクライアントへ送っていない（点滅しない無敵なので見た目は同じ）
  - 王冠（MatchCrown）と開始の演出（StartCountdownCinematic。カウントダウンの間に1人ずつ寄るカメラ）は、中川さんの設定（`m_playInNetMatch`）でネット対戦では出さない。リザルトの1位の王冠は出る
  - ステージ25（書き初めの半紙）・26（縁側のねずみ花火）は、ステージセレクトに入ったのでネット対戦でも選べる（NetCharacters.asset のステージ 11個）。
    ねずみ花火は中川さんが `INetGimmickState`・`GimmickNet.Relay` を入れてくれている。墨の筆跡は各 PC で届いた体・積み木の位置から線を引く（2026-12-29 にクライアント側も確認）。ねずみ花火のクライアント側も 2026-12-29 に確認した
  - CPU・ストーリーはネット対戦には無い（CPU の変更は取り込んでいない）

- 試合
  - 試合中に入ってきた人は待機して、次の試合から出る（下のロビー）
  - ルールはホストが Start のメニューで選ぶ（セレクト画面はネット対戦では使わない）
  - ロビー（2026-11-13）: 流れ（接続後は試合のシーンで待ち、Start のメニューで各自が選ぶ）はそのまま。
    - 状態（`NetMatchPlayer.NetStatus`。ホストが決めて配る）: 準備中・準備完了・観戦・待機・試合中・えらんでいる
      - 準備完了はホスト以外が自分で切り替える（メニュー・キャラ/ステージの画面の Start・ボタン）。キャラ・ステージを変えると外れる。ホストに準備状態は無い（枠に札も出さない）
      - ホストは、試合に出る人が1人以上いて、ホスト以外が全員準備完了か観戦のときだけ始められる（`NetMatch.CanStart`）。
        メニューの「試合を はじめる」のほか、ワンボタン（キーボード N・コントローラーの右スティック押しこみ R3。ゲーム・メニューで使っていないボタン）でも始まる
      - キャラ・ステージの画面: 右上の「じゅんび完了」ボタン・Start で準備完了にしてロビーに戻る。B は画面で変えたものを保存せずに戻る（開いたときのキャラ／ステージの票・準備完了に戻す。どちらもメニューも閉じる）。
        ホスト・観戦の人は準備完了が無いので、右上のボタンは「もどる」
      - 準備完了なら、選ぶ画面を開いていても状態は「準備完了」（「えらんでいます」より優先）
      - 観戦はだれでも自分で切り替える（開始待ちの間。体を消して試合に出さない。部屋にいる間は試合をまたいで覚えておく）
      - 試合中に入ってきた人は待機（体を出さない）。試合の上に待機画面（全員の状態）を重ねる。Start のメニューで「観戦する」を選ぶと閉じて試合を見られる
    - ロビーの枠（`NetLobbyPanels`）: 開始待ちの間は MatchHud を隠し、同じ見た目の枠で全員（観戦の人も）の状態・選んだステージ・ホストの印を出す
    - キャラ・ステージを選ぶ画面（`NetCharacterScreen`・`NetStageScreen`）: キャラクターセレクト・ステージセレクト（ローカル）と同じ見た目と操作
      （マス・自分のカーソル・コイン・自分の枠・3D のプレビュー）。部品は `NetSelectLook`（MatchSelect と同じ作りを写したもの。藤原さんのファイルは変えていない）。
      素材（SelectRoster・フォント・角丸と丸の画像）は NetCharacters.asset に設定
    - ステージの一覧は SelectRoster（藤原さん）と同じ11個。ステージ21〜24 はローカルのステージセレクトにもまだ入っていない（「Fujihara > ステージ一覧を更新」が必要）
  - 名札・HUD の「頭の高さ」（`DarumaStack.Height`）: 2026-11-13 から、クライアントはホストから届いた段数で出す（中平さんの `DarumaStack.NetCount`。ユーザー了承済み）
- ギミック
  - シューターの矢印・加速床の輪などの飾りの点滅はホストとずれる（見た目だけ）
  - 2026-11-13 にクライアントでも出るようにした（中川さんのファイル。ユーザー了承済み）:
    - シューター・加速床・ワープ: 飛ばした・乗った・入った/出たときのエフェクト・音を `GimmickNet.Relay` で送る。ワープの入口・出口の光り方とバンパーの膨らみは `INetGimmickState`
    - 加速床・低重力の、乗っている間の粒: クライアントは `GimmickUtil.OverlapBoxForView`（影響を与えない、見た目用の範囲の検索）で相手を探して出す。
      積まれている積み木は `GimmickNet.ViewFilter`（`NetGimmickSync` が入れる）で外す
    - ワープの判定はホストだけ（クライアントで幽霊を勝手に送らないように）
  - ワープなどの瞬間移動: ホストで1フレームに大きく動いたものを `NetTeleportWatch` が見つけて `NetworkTransform.Teleport` で送る（クライアントですべらずに移る）
  - ステージ19・20: ルーレットの賭けの表のチップが落ちる・弾む動き、ビリヤードの入れ替えの予告の輪は、クライアントが自分で進める（ホストと少しずれる）。
    入れ替えの予告の輪は、クライアントでは出ているキャラ全員に出る（ホストはやられ中などを除く）
  - ステージ21〜24（氷床・麻雀・サンドバッグ。2026-11-12 に本編に入った）: 中川さんがネット対戦用の仕組み（`INetGimmickState`・`GimmickNet.Relay`）を入れてくれていたので、
    2026-11-13 に NetStages を作り直して取り込んだ。ホストで、氷が割れて落ちる・サンドバッグの破裂・麻雀のポン → ツモ → 補充まで動き、積み木がネットワークに乗るのを確認（クライアント側も 2026-11-13 に MPPM で確認済み）
  - ギミックが Instantiate した直後の積み木に付ける勢い（linearVelocity・Launch）が、ネット用の積み木では消えていた（NetworkRigidbody が Spawn まで物理を止めるため）。
    2026-11-13 から、ホストで作った積み木は `NetworkTumiki.Awake` で物理を止めずにおく（サンドバッグの破裂・麻雀の補充・ビリヤードの噴水・ルーレットの積み木の雨が、ローカルと同じく飛ぶ）
  - **AllStages にステージが足されたら、`Tools → ネット対戦 → NetStages を AllStages から作り直す` で取り込む**（ネット用の部品・設定は写される）
    ステージの数値を変えただけでも、作り直さないとネット対戦には入らない（2026-11-18 に、中川さんの積み木が出る範囲の調整（11-17）を取り込んだ）
  - ステージ19・20 のように、ホストだけで動くギミックを新しく作るときは、`INetGimmickState` を付けて状態を送り、
    エフェクト・音は `GimmickNet.Relay()` の範囲で出す（`Nakagawa/Scripts/Gimmicks/Common/GimmickNet.cs` の説明を参照）
- ヒットストップ・カメラの揺れ・効果音（A-09, C-06）: 2026-11-13 に対応（下のギミックの演出・頭の高さとあわせて、クライアント側も MPPM で確認済み）
  - 試合の BGM・効果音（藤原さんの MatchAudio）は、Match を後から表示するので付いていなかった（ホストも）。`NetMatch.AttachMatchExtras` で付ける
  - 当たった・打ち返した・拾った（`TumikiBlock.Hit`・`DarumaHammer.Hit / ShotFired`・`AnyPickedUp`）はホストでしか起きないので、`NetEffects` が送る。
    クライアントでは、見た目と音を出すもの（CameraShake・MatchAudio・HammerHitEffect・TumikiCatchEffect）の受け取るメソッドにだけ渡す
    （知らせそのものは起こさない。実績・必殺技ゲージがクライアントで二重に数えないように。実績は `NetAchievements` が、した人の PC へ別に送る）
  - 脱落の揺れ・音は `NetEliminationSync` が出す
  - ヒットストップ（`HitStop`）は、ホストで始まったのを `NetHitStopWatch` が見つけて送る（キャラ・幽霊は NetworkHammerView、積み木は NetworkTumiki）
  - 拾った音の高さ・ジャンプの音（2026-11-13。藤原さんの MatchAudio に足した。ユーザー了承済み）:
    拾った音は `DarumaStack.NetCount`（`NetEffects` が拾った知らせといっしょにホストの段数を入れる）で高さを決める。
    ジャンプはホストの MatchAudio が見つけたとき `MatchAudio.Jumped` を出し、`NetEffects` が送って、クライアントは `MatchAudio.PlayJump` で鳴らす
- 脱落の演出（EliminationCinematic。B-11）は 2026-11-12 に対応・クライアント側も確認済み:
  ホストは脱落を `NetEliminationSync`（NetMatch に付けた）で送り、クライアントは同じ設定でエフェクト・カメラの寄り・スロー（`Time.timeScale`）を出す。
  クライアントのスローは知らせが届いてから始まるので、通信の遅れの分だけ遅れる。いわだるの隕石のように演出を止めているときは送らない
- 新キャラ7体のネット用 Variant は 2026-11-11 に作った（キャラ選択）
- 必殺技（B-03）は 2026-11-11〜12 に対応（下の「必殺技」）。クライアント側も 2026-11-12 に確認済み
- パッシブは 2026-11-12 に対応（`Yurube.SpecialNet` を使う。クライアント側も確認済み）
  - どのパッシブも、勝負に関わる処理（弾速・移動速度・積み木を増やす/落とす・蛇行・ホーミング・岩化）はホストだけで動かし、クライアントでは `SpecialNet.IsClient` で止める
  - あかだるの残光・いわだるの岩の破片: 付けたときにホストが知らせる（`AkadaruPassive` / `IwaPassive` が `INetSpecial`）
  - あおだるの風・残像: 積んでいる色の数を `NetworkDarumaCharacter` が配り（`SpecialNet.CountColor`）、速さはクライアントで位置の動きから出す
  - きだるの増える積み木: `SpecialNet.InstantiateBlock` で、ホストは `<名前>_Net`（Tumiki_Net）を作って**積む前に**配る（積んでから配ると NetworkRigidbody が物理を戻して落ちる）
  - へびだる・みだる・だるきんぐ: ホストで動いた結果（積み木の動き・消えた積み木）がそのまま届くので、クライアントでは何もしない
  - だるまおとし（二段抜き）: 2段目を抜くのはホストだけ。スタックの数と抜いた場所を送り、クライアントは丸と輪だけを出す（2026-12-29）
  - 実績も、した人の PC で数える（2026-12-29。`NetAchievements`）
- キャラ選び（NetSessionMenu）: キャラクターセレクトと同じく、まだ選べない報酬キャラは並べず、最後に「ランダム」を置く（試合のシーンに入るたびに選び直す）
  - 2026-11-17 に報酬キャラが だるきんぐ → だるまおとし に変わった（藤原さん。`AchievementRewards`）。だるきんぐは最初から選べる。
    だるまおとしのネット用プレハブ（`Darumaotoshi_Net.prefab`）は 2026-12-12 に作った。解放していれば選べる
  - ランダムは、選ぶ画面に並んでいるキャラ（`NetCharacterList.SelectableCharacters`。SelectRoster.characterOrder の並びで選べるもの）から選ぶ（2026-11-18。
    それまでは一覧に無い試作キャラ chara5・chara6 も当たっていた）
- だるきんぐのマント・剣（2026-11-17 に本編に入った。藤原さんの `GameModelSwapper`・`CharacterData.extraModels / weaponReach`）: ネット側の変更なしで動く（2026-11-18 にホストで確認）。
  マントと剣の見た目はホスト・クライアントそれぞれの `GameModelSwapper` が付け（クライアントはプレハブの名前からキャラを探す）、
  剣の届く距離（`HammerParams.HitReachScale` × 2）はホストの当たり判定で効く。必殺技の溜め中にマントが大きくなびくのは、クライアントでも `DaruKingSpecial` の状態が動くので出る
- だるきんぐのエクスカリバーの調整（2026-11-13 中平さん。詠唱中の向き変えの上限・カットインのあと斬るまでの待ち `Windup`）: `DaruKingSpecial` の中でネット対応済み（クライアントは確定した向きが届いてから同じ流れ）
- 磁石（`CollectorPassive`。2026-11-17 に止まっている間だけ引き寄せるように変わった）は特殊ブロックの仕組みなので、ネット対戦では今も未対応（下の特殊ブロック）
- 試合中（始まってから終わるまで）はネット対戦のメニューを開けない
- 特殊ブロック（Shitaka/, Yurube/Script/Blocks）
- 1台に複数人、CPU（インターネット対戦は試作あり。「インターネット対戦（Unity Relay）の試作」）
- チーム戦（2026-11-09 に本編に入った。`MatchRules.teams` / `Entry.team`）: 2026-11-18 にネット対戦も対応（ホストで確認。2人以上での試合はまだ）
  - ルール: ホストがメニューの「たたかい方 ＜個人戦／チーム戦＞」で切り替える（`NetMatch.RulesData.Teams`。右上のルールの表示に「チーム戦」と出る）
  - チーム: 一人ひとりが選ぶ（`NetMatchPlayer.Team`。0 赤・1 青・2 緑・3 黄。最初はキャラクターセレクトと同じく番号から 1P 赤・2P 青…）。
    メニューの「チーム ＜赤チーム＞」か、キャラを選ぶ画面の自分の枠の旗（A で 赤 → 青 → 緑 → 黄）で変える。変えると準備完了は外れる。
    キャラ画面を B で閉じたときはチームも元に戻す。選んだチームは部屋にいる間だけ覚える（`SavedTeam`。`ResetChoices` で戻す）
  - 始められる条件: キャラクターセレクトと同じく、試合に出る人が2チーム以上に分かれていること（`NetMatch.NeedOtherTeam`。メニューと右上に「チーム分けが まだ」）
  - 試合: ホストが `Entry.team`（個人戦は -1）を入れるだけで、味方に当たらない・チームで勝ち負け・CPU の判断などは `DarumaMatch` がそのまま行う。
    クライアントも `Entry.team` を入れる（リザルトの「〇チーム の勝ち」）。試合が終わったら `IsTeamBattle`・`WinnerTeam` を送る
  - ロビーの枠: チーム戦のときは、ふちと背景がチームの色になり、名札の右にチームの旗を出す（枠の上は必殺技のゲージと重なるので枠の中）
  - 試合中の画面にチームの表示はない（ローカルと同じ）

## インターネット対戦（Unity Relay）の試作（2026-12-31）

- 使い方: メニューの「オンライン」で ↑↓ を押して「インターネット」にする → ホストの画面に出る「さんかコード」（6文字）を、さんかする人が入れる。
- 確認したこと（エディター1つで）: 東京の中継（asia-northeast1）につながる。部屋づくり 約2秒・参加 約1.5秒・往復 50〜87ms。Netcode のクライアントが中継越しに入り、ホストの人数が 2 になる。
  抜けると 1 に戻る。まちがったコードのお知らせ。そのあと LAN のホストにも戻せる。
- **まだ**: PC 2台・別の回線での試合。↑↓ の切り替えとコードの手入力（キー操作）。
- 送る量の実測（CPU 4人、クライアント1人あたり、見出しは含まない）: 基本の闘技場 15KB/秒・ステージ30（DebugStage30）36KB/秒・ビリヤード 45KB/秒。
  Relay の無料枠は平均同時接続 50人・通信量は同時接続1人あたり月3GiB。少人数だと通信量の枠も小さくなるので、**今の量では超えそう**
  （アジアは 1GiB 0.16ドル。支払い方法を登録せずに超えると、サービスが止まる）。使った量は Unity のダッシュボードで見られる。
- 次にやること: ①PC 2台で試す ②表示の余裕を増やす（`NetClientTuning.kServerBufferTicks` は LAN 向けの 1。乱れた回線のまねでは、0.1秒にすると止まりが 7回 → 0回。中継のときだけ増やす）
  ③送る量を減らす（位置の送り方・刻み） ④違う版どうしがつながらないようにする（`ProtocolVersion` が 0 のまま）

## 6. 次にやること（優先度順・タスク一覧から）

1. ~~クライアント側の確認~~（2026-11-03 済み。上の「動作確認の状況」）
2. 共有スクリプトのルール案（`Docs/SharedScriptRules.md`）をチームで決める。今回触ったファイルを作成者に伝える（A-01）
3. PC 2台で LAN テスト（A-13。フェーズ1の完了条件）
4. その後 P1: ヒット演出の同期（A-09）、新キャラのネット用 Variant（B-01）、必殺技ボタンを DarumaCommand に追加（B-03）、
   メニュー→ロビー→キャラ選択→リザルトのネット化（B-06〜B-10）、スロー演出（B-11）
   （B-09 シーン遷移・B-10 リザルトは「試合 → リザルト → NetStages」の形で一部済み。セレクト画面のネット化（B-07）ができたら、戻り先をそこにする）
