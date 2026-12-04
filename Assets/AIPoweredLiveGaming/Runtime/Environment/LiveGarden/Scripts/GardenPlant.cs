namespace AIPoweredLiveGaming
{
using System;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(GardenPlantAnimator))]
public sealed class GardenPlant : MonoBehaviour
{
    private GardenPlantAnimator animator;
    private GardenPlantAnimationSet[] animationSets;
    private Action<GardenPlant> deathAnimationCompleted;

    private bool initialized;
    private bool isDying;
    private float remainingSeconds;
    private GardenPlantType currentType;

    public string UserId { get; private set; }
    public string DisplayName { get; private set; }
    public GardenPlantType CurrentType => currentType;
    public float RemainingSeconds => Mathf.Max(0f, remainingSeconds);
    public int RemainingMinutes => Mathf.CeilToInt(RemainingSeconds / 60f);
    public bool IsDying => isDying;
    public RectTransform RectTransform => (RectTransform)transform;

    private void Awake()
    {
        animator = GetComponent<GardenPlantAnimator>();
    }

    public bool Initialize(
        string userId,
        string displayName,
        int initialCoins,
        Vector2 visualSize,
        GardenPlantAnimationSet[] sets,
        Sprite avatarSprite,
        Action<GardenPlant> onDeathAnimationCompleted)
    {
        if (initialCoins <= 0)
        {
            Debug.LogWarning("GardenPlant: Initial coin amount must be greater than zero.", this);
            return false;
        }

        animator = animator != null ? animator : GetComponent<GardenPlantAnimator>();
        if (animator == null)
        {
            Debug.LogError("GardenPlant: GardenPlantAnimator is missing.", this);
            return false;
        }

        UserId = userId;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? userId : displayName;
        animationSets = sets;
        deathAnimationCompleted = onDeathAnimationCompleted;
        remainingSeconds = (float)((long)initialCoins * 60L);
        currentType = ResolveType(remainingSeconds);
        isDying = false;

        GardenPlantAnimationSet selectedSet = FindSet(currentType);
        if (selectedSet == null)
        {
            Debug.LogError("GardenPlant: Animation set not found for " + currentType + ".", this);
            return false;
        }

        initialized = true;
        animator.Initialize(selectedSet, visualSize, avatarSprite);
        return true;
    }

    public void AddCoins(int coins, Sprite avatarSprite = null)
    {
        if (!initialized || coins <= 0)
            return;

        long addedSeconds = (long)coins * 60L;
        remainingSeconds = Mathf.Min(
            remainingSeconds + (float)addedSeconds,
            999999999f
        );

        if (avatarSprite != null)
            SetAvatar(avatarSprite);

        if (isDying)
        {
            isDying = false;
            animator.CancelCurrentAnimationAndResumeIdle();
        }

        // Evolution is one-way: a plant can upgrade, but never downgrade.
        GardenPlantType earnedType = ResolveType(remainingSeconds);
        if (earnedType > currentType)
        {
            currentType = earnedType;
            GardenPlantAnimationSet upgradedSet = FindSet(currentType);
            if (upgradedSet != null)
            {
                animator.SetAnimationSet(upgradedSet);
                animator.PlayBirth();
            }
            else
            {
                Debug.LogError("GardenPlant: Missing animation set for evolution to " + currentType + ".", this);
            }
        }
    }

    public void SetAvatar(Sprite avatarSprite)
    {
        if (animator != null && avatarSprite != null)
            animator.SetAvatarSprite(avatarSprite);
    }

    private void Update()
    {
        if (!initialized || isDying)
            return;

        remainingSeconds -= Time.unscaledDeltaTime;
        if (remainingSeconds <= 0f)
        {
            remainingSeconds = 0f;
            BeginDeath();
        }
    }

    private void BeginDeath()
    {
        if (isDying)
            return;

        isDying = true;

        if (animator == null)
        {
            CompleteDeathAnimation();
            return;
        }

        animator.PlayDeath(CompleteDeathAnimation);
    }

    private void CompleteDeathAnimation()
    {
        // A new gift may have revived this plant while the death animation was playing.
        if (!isDying)
            return;

        deathAnimationCompleted?.Invoke(this);
    }

    private GardenPlantType ResolveType(float seconds)
    {
        if (seconds > 100f * 60f)
            return GardenPlantType.Cactus;

        if (seconds >= 11f * 60f)
            return GardenPlantType.Sunflower;

        return GardenPlantType.Rose;
    }

    private GardenPlantAnimationSet FindSet(GardenPlantType type)
    {
        if (animationSets == null)
            return null;

        for (int i = 0; i < animationSets.Length; i++)
        {
            if (animationSets[i] != null && animationSets[i].plantType == type)
                return animationSets[i];
        }

        return null;
    }
}

}
