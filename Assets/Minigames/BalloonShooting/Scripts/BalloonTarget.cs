using System;
using UnityEngine;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Target balloon that bobs gently in place and pops when hit by a projectile.
    /// </summary>
    public class BalloonTarget : MonoBehaviour
    {
        [Header("Scoring")]
        [SerializeField] private int pointValue = 10;

        [Header("Floating Motion")]
        [SerializeField] private bool enableBobbing = true;
        [SerializeField] private float bobAmplitude = 0.08f;
        [SerializeField] private float bobFrequency = 1.6f;

        [Header("Pop Feedback")]
        [SerializeField] private ParticleSystem popParticlesPrefab;
        [SerializeField] private AudioClip popClip;

        public event Action<BalloonTarget, int> OnPopped;

        private Vector3 _baseLocalPosition;
        private float _phaseOffset;
        private bool _isPopped;

        private void Awake()
        {
            _baseLocalPosition = transform.localPosition;
            _phaseOffset = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
        }

        private void Update()
        {
            if (_isPopped || !enableBobbing) return;

            float yOffset = Mathf.Sin(Time.time * bobFrequency + _phaseOffset) * bobAmplitude;
            transform.localPosition = _baseLocalPosition + new Vector3(0f, yOffset, 0f);
        }

        /// <summary>
        /// Resets the balloon at its base position so it can be popped again.
        /// </summary>
        public void ResetTarget()
        {
            _isPopped = false;
            transform.localPosition = _baseLocalPosition;
            gameObject.SetActive(true);
        }

        /// <summary>
        /// Pops the balloon, spawns optional VFX/SFX, and notifies listeners.
        /// </summary>
        public void Pop(Vector3 hitPoint)
        {
            if (_isPopped) return;
            _isPopped = true;

            SpawnPopEffects(hitPoint);
            OnPopped?.Invoke(this, pointValue);
            gameObject.SetActive(false);
        }

        private void SpawnPopEffects(Vector3 hitPoint)
        {
            if (popParticlesPrefab != null)
            {
                ParticleSystem burst = Instantiate(popParticlesPrefab, hitPoint, Quaternion.identity);
                burst.Play();
                Destroy(burst.gameObject, burst.main.duration + burst.main.startLifetime.constantMax + 0.5f);
            }

            if (popClip != null)
            {
                AudioSource.PlayClipAtPoint(popClip, hitPoint, 0.85f);
            }
        }
    }
}
