using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

public class TweenPlayer : MonoBehaviour
{
    [SerializeField] bool autoPlay = false;
    [SerializeField] List<TweenPlaybackItem> tweenPlaybacks;

    [Header("On All Complete")]
    [Tooltip("Seconds to wait after every item has completed before invoking OnAllComplete.")]
    [SerializeField, Min(0f)] float onAllCompleteDelay = 0f;
    [SerializeField] UnityEvent onAllComplete;

    bool isPlaying = false;

    float durationPassed = 0;

    bool allCompleted = false;
    bool allCompleteInvoked = false;
    float allCompleteDelayElapsed = 0f;

    /// <summary>
    /// Invoked once every item has completed, after <see cref="onAllCompleteDelay"/> seconds.
    /// Items using a looping playback mode never complete, so this will not fire while any are present.
    /// </summary>
    public UnityEvent OnAllComplete => onAllComplete;

    #region METHODS
    #region PUBLIC
    public void Pause()
    {
        isPlaying = false;
    }

    public void Play()
    {
        isPlaying = true;
    }

    public void Stop()
    {
        Pause();

        foreach (var playback in tweenPlaybacks)
        {
            playback.module.Reset();
            playback.hasCompleted = false;
            playback.delayElapsed = 0f;
        }

        durationPassed = 0;
        ResetAllCompleteState();
    }

    /// <summary>
    /// Jumps every item to its end state. OnAllComplete is invoked immediately (the delay is skipped)
    /// unless <paramref name="invokeOnAllComplete"/> is false.
    /// </summary>
    public void CompleteAll(bool invokeOnAllComplete = true)
    {
        foreach (var playback in tweenPlaybacks)
        {
            playback.module.Complete();
            playback.hasCompleted = true;
        }
        Pause();

        allCompleted = true;
        if (invokeOnAllComplete && !allCompleteInvoked)
        {
            allCompleteInvoked = true;
            onAllComplete?.Invoke();
        }
    }
    #endregion

    #region PRIVATE
    void ResetAllCompleteState()
    {
        allCompleted = false;
        allCompleteInvoked = false;
        allCompleteDelayElapsed = 0f;
    }

    bool AreAllPlaybacksCompleted()
    {
        if (tweenPlaybacks == null || tweenPlaybacks.Count == 0) return false;

        for (int i = 0; i < tweenPlaybacks.Count; i++)
        {
            if (!tweenPlaybacks[i].hasCompleted) return false;
        }
        return true;
    }

    void UpdateAllComplete()
    {
        if (allCompleteInvoked) return;

        if (!allCompleted)
        {
            if (!AreAllPlaybacksCompleted()) return;
            allCompleted = true;
            allCompleteDelayElapsed = 0f;
        }

        // Delay counts from the frame the last item completed, and pauses with the player.
        if (allCompleteDelayElapsed < onAllCompleteDelay)
        {
            allCompleteDelayElapsed += Time.deltaTime;
            return;
        }

        allCompleteInvoked = true;
        onAllComplete?.Invoke();
    }
    #endregion

    #region UNITY
    void Start()
    {
        if (autoPlay) Play();
    }

    void Update()
    {
        if (!isPlaying) return;

        if (!allCompleted)
        {
            for (int i = 0; i < tweenPlaybacks.Count; i++)
            {
                var playback = tweenPlaybacks[i];

                try
                {
                    switch (playback.delayMode)
                    {
                        case TweenPlaybackItem.TweenDelayMode.WaitForSeconds:
                            if (durationPassed < playback.delay)
                            {
                                continue;
                            }
                            break;
                        case TweenPlaybackItem.TweenDelayMode.WaitForPrevious:
                            if (i == 0)
                            {
                                continue;
                            }

                            var previousPlayback = tweenPlaybacks[i - 1];
                            if (!previousPlayback.hasCompleted)
                            {
                                continue;
                            }

                            // Optional extra wait, counted from the frame the previous item completed.
                            if (playback.delayElapsed < playback.delay)
                            {
                                playback.delayElapsed += Time.deltaTime;
                                continue;
                            }
                            break;
                        default:
                            break;
                    }
                    if (!playback.isPlaying) playback.isPlaying = true;

                    playback.module.OnTweenUpdate();

                    if (playback.module.durationPassed >= playback.module.duration && playback.module.playbackMode == TweenPlaybackMode.Once)
                    {
                        playback.hasCompleted = true;
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"Error in {playback.GetType()}: {e.Message}");
                }
            }

            durationPassed += Time.deltaTime;
        }

        UpdateAllComplete();
    }
    #endregion
    #endregion
}
