using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Self-contained minigame manager for the shareable Balloon Shooting prefab.
    /// Tracks score, popped balloons, and resets targets.
    /// </summary>
    public class BalloonMinigameManager : MonoBehaviour
    {
        [Header("UI")]
        [SerializeField] private TextMeshProUGUI scoreText;

        [Header("Auto Respawn")]
        [SerializeField] private bool autoRespawnAllOnClear = true;
        [SerializeField] private float respawnDelay = 2.0f;

        private readonly List<BalloonTarget> _targets = new();
        private int _score;
        private int _poppedCount;

        private void Awake()
        {
            RefreshTargetList();
            UpdateScoreUI();
        }

        private void OnEnable()
        {
            foreach (var target in _targets)
            {
                if (target != null) target.OnPopped += HandleBalloonPopped;
            }
        }

        private void OnDisable()
        {
            foreach (var target in _targets)
            {
                if (target != null) target.OnPopped -= HandleBalloonPopped;
            }
        }

        /// <summary>
        /// Resets score and reactivates all child balloon targets.
        /// </summary>
        public void ResetMinigame()
        {
            CancelInvoke(nameof(RespawnAllTargets));
            _score = 0;
            _poppedCount = 0;
            RespawnAllTargets();
            UpdateScoreUI();
        }

        private void RefreshTargetList()
        {
            _targets.Clear();
            _targets.AddRange(GetComponentsInChildren<BalloonTarget>(true));
        }

        private void HandleBalloonPopped(BalloonTarget target, int points)
        {
            _score += points;
            _poppedCount++;
            UpdateScoreUI();

            if (autoRespawnAllOnClear && _poppedCount >= _targets.Count && _targets.Count > 0)
            {
                Invoke(nameof(RespawnAllTargets), respawnDelay);
            }
        }

        private void RespawnAllTargets()
        {
            _poppedCount = 0;
            foreach (var target in _targets)
            {
                if (target != null) target.ResetTarget();
            }
        }

        private void UpdateScoreUI()
        {
            if (scoreText == null) return;
            scoreText.text = $"Score: {_score}\nBalloons: {_poppedCount}/{_targets.Count}";
        }
    }
}
