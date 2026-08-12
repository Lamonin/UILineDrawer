using Unity.Mathematics;
using UnityEngine;

namespace Maro.UILineDrawer.Samples
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UILineDrawer))]
    public sealed class ExampleLineAnimation : MonoBehaviour
    {
        [SerializeField, Min(0.0f)]
        private float amplitude = 42.0f;

        [SerializeField, Min(0.0f)]
        private float speed = 1.5f;

        [SerializeField, Min(0.001f)]
        private float spatialFrequency = 0.018f;

        [SerializeField]
        private float phaseOffset;

        private UILineDrawer _line;
        private BezierKnot2D[] _restKnots;
        private BezierKnot2D[] _animatedKnots;
        private float _elapsedTime;

        private void OnEnable()
        {
            _line = GetComponent<UILineDrawer>();
            CacheRestPose();
            _elapsedTime = phaseOffset;
        }

        private void Update()
        {
            if (_line == null)
                return;

            if (_restKnots == null || _line.Spline.Count != _restKnots.Length)
                CacheRestPose();

            _elapsedTime += Time.deltaTime * speed;

            for (int i = 0; i < _restKnots.Length; i++)
            {
                BezierKnot2D knot = _restKnots[i];
                float phase = _elapsedTime + knot.Position.x * spatialFrequency;
                knot.Position += new float2(
                    Mathf.Cos(phase * 0.65f) * amplitude * 0.12f,
                    Mathf.Sin(phase) * amplitude);
                _animatedKnots[i] = knot;
            }

            _line.UpdatePoints(_animatedKnots);
        }

        private void OnDisable()
        {
            if (_line != null && _restKnots != null)
                _line.UpdatePoints(_restKnots);
        }

        private void CacheRestPose()
        {
            int count = _line.Spline.Count;
            _restKnots = new BezierKnot2D[count];
            _animatedKnots = new BezierKnot2D[count];

            for (int i = 0; i < count; i++)
                _restKnots[i] = _line.Spline[i];
        }
    }
}
