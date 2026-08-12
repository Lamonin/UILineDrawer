using UnityEngine;

namespace Maro.UILineDrawer.Samples
{
    public class ExampleRotation : MonoBehaviour
    {
        [SerializeField]
        private float rotationSpeed = 45.0f;


        void Update()
        {
            transform.Rotate(Vector3.forward, rotationSpeed * Time.deltaTime);
        }
    }
}