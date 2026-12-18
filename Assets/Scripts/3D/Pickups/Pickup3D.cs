using UnityEngine;

public enum Pickup3DType
{
    Coin,
    Heart,
    Diamond
}

public class Pickup3D : MonoBehaviour
{
    public Pickup3DType type = Pickup3DType.Coin;
    public int amount = 1;

    private bool collected;

    private void OnTriggerEnter(Collider other)
    {
        if (collected)
            return;

        if (!other.CompareTag("Player"))
            return;

        if (HUDManager.Instance == null)
            return;

        collected = true;

        string charId = ProfileManager.GetSelectedCharacterId();

        switch (type)
        {
            case Pickup3DType.Coin:
                {
                    float characterMultiplier =
                        BonusCalculator.GetCoinPickupMultiplier(charId);

                    int finalAmount = Mathf.Max(
                        1,
                        Mathf.RoundToInt(
                            amount * characterMultiplier
                        )
                    );

                    HUDManager.Instance.AddCoins(finalAmount);
                    RunAnalyticsTracker.RecordCoins(
                        finalAmount,
                        AnalyticsValues.SourcePickup);

                    if (RunModeChallengeManager3D.Instance != null)
                    {
                        RunModeChallengeManager3D.Instance
                            .OnCoinCollected(finalAmount);
                    }

                    if (AudioManager3D.Instance != null)
                    {
                        AudioManager3D.Instance.PlayCoin();
                    }

                    break;
                }

            case Pickup3DType.Heart:
                {
                    float multiplier =
                        BonusCalculator.GetHeartHealMultiplier(charId);

                    HUDManager.Instance.AddHealth(amount * multiplier);

                    if (AudioManager3D.Instance != null)
                    {
                        AudioManager3D.Instance.PlayHeart();
                    }

                    break;
                }

            case Pickup3DType.Diamond:
                {
                    HUDManager.Instance.AddDiamonds(amount);
                    RunAnalyticsTracker.RecordCrystals(
                        amount,
                        AnalyticsValues.SourcePickup);
                    break;
                }
        }

        Destroy(gameObject);
    }
}
