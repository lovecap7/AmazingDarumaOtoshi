using UnityEngine;

// 人が操作する操作の供給元の目印(ジャンプでスタミナを使う)。ネット対戦の人の入力(NetworkCommandSource)が付ける。
// ローカルの人(DarumaInputHandler・KeyboardDarumaInput)と CPU は DarumaCharacter が型で見分けている
public interface IStaminaCommandSource { }

// ダッシュのスタミナの計算。キャラクターが物理ステップごとに Tick を呼ぶ
public sealed class DashStamina
{
    const float kEpsilon = 0.0001f;

    float m_recoverWait;

    // 残りのスタミナ(0〜1)
    public float Ratio { get; private set; } = 1.0f;
    // ジャンプのスタミナの効率(レベル用 2026-11-24。2026-11-26 からジャンプの消費だけに効く)
    // 2 ならジャンプの消費が半分。ダッシュ・ブリンク・時間での回復には効かない。1 で今までどおり
    public float Efficiency { get; set; } = 1.0f;
    float Eff => Mathf.Max(0.01f, Efficiency);
    // スタミナ切れ。一定量まで回復し、ボタンを離すまで走れない
    public bool IsExhausted { get; private set; }
    // このステップで走っているか
    public bool IsDashing { get; private set; }

    // ジャンプ・ブリンクなどで一度にスタミナを使う。足りなければ何もせず false
    // useEfficiency: ジャンプのときだけ true(Efficiency で消費が減る)
    public bool TryConsume(float cost, DashParams param, bool useEfficiency = false)
    {
        if (useEfficiency) cost /= Eff;
        // 小数の誤差で最後の1回分が足りなくならないように、わずかな差は足りているとみなす
        if (Ratio + kEpsilon < cost) return false;
        Ratio -= cost;
        if (Ratio <= kEpsilon) Ratio = 0.0f;
        m_recoverWait = param.RecoverDelay;
        if (Ratio <= 0.0f) IsExhausted = true;
        return true;
    }

    // 積み木に乗ったときなどに、一度にスタミナを回復する
    public void Recover(float amount)
    {
        Ratio = Mathf.Min(1.0f, Ratio + amount);
    }

    // 全回復する。スタミナ切れも解く(ちえだるの必殺技の発動)
    public void RecoverFull()
    {
        Ratio = 1.0f;
        IsExhausted = false;
        m_recoverWait = 0.0f;
    }

    // wantDash: ダッシュボタンを押して移動している / canRecover: 回復できる状態か(空中では回復しない)
    public bool Tick(bool wantDash, bool canRecover, float dt, DashParams param)
    {
        // 押しっぱなしのまま回復と消費を細かく繰り返さないよう、離すまで再開しない
        if (IsExhausted && !wantDash && Ratio >= param.RestartRatio) IsExhausted = false;

        IsDashing = wantDash && !IsExhausted;
        if (IsDashing)
        {
            Ratio = Mathf.Max(0.0f, Ratio - dt / param.StaminaSeconds);
            m_recoverWait = param.RecoverDelay;
            if (Ratio <= 0.0f) IsExhausted = true;
            return true;
        }

        // 着地してから回復の待ち時間を数え始める
        if (!canRecover)
        {
            m_recoverWait = param.RecoverDelay;
            return false;
        }

        if (m_recoverWait > 0.0f)
        {
            m_recoverWait -= dt;
            return false;
        }
        Ratio = Mathf.Min(1.0f, Ratio + dt / param.RecoverSeconds);
        return false;
    }
}
