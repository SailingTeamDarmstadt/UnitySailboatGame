using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>Raises <see cref="Hit"/> for every collision its GameObject's rigidbody starts (test tooling).</summary>
    public class CollisionReporter : MonoBehaviour
    {
        public event Action<Collision> Hit;

        void OnCollisionEnter(Collision c)
        {
            if (Hit != null) Hit(c);
        }
    }
}
