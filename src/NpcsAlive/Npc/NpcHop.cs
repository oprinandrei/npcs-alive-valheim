using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// A jump along an arc to a point down or up, for a body the navmesh cannot take there. Moves the body every
    /// physics step without gravity or collisions, so it passes over eaves and edges, then lands it.
    /// </summary>
    internal sealed class NpcHop : MonoBehaviour
    {
        private Vector3 _from, _to;
        private float _t, _duration;
        private Rigidbody _body;

        public static bool Busy(GameObject go) => go.TryGetComponent(out NpcHop hop) && hop.enabled;

        public static void Start(GameObject go, Vector3 to)
        {
            if (!go.TryGetComponent(out NpcHop hop))
            {
                hop = go.AddComponent<NpcHop>();
            }
            hop._from = go.transform.position;
            hop._to = to + Vector3.up * 0.1f;
            hop._t = 0f;
            hop._duration = Mathf.Clamp(0.4f + Vector3.Distance(hop._from, to) * 0.06f, 0.5f, 1.2f);
            hop._body = go.GetComponent<Rigidbody>();
            if (hop._body != null)
            {
                hop._body.useGravity = false;
                hop._body.detectCollisions = false;
                hop._body.linearVelocity = Vector3.zero;
            }
            hop.enabled = true;
        }

        private void FixedUpdate()
        {
            _t += Time.fixedDeltaTime / _duration;
            float t = Mathf.Clamp01(_t);
            Vector3 p = Vector3.Lerp(_from, _to, t);
            // Up by at least a metre over the higher end, like a jump.
            float peak = Mathf.Max(_from.y, _to.y) + 1f - Mathf.Lerp(_from.y, _to.y, 0.5f);
            p.y += 4f * peak * t * (1f - t);
            if (_body != null)
            {
                _body.position = p;
                _body.linearVelocity = Vector3.zero;
            }
            transform.position = p;
            if (t >= 1f)
            {
                if (_body != null)
                {
                    _body.useGravity = true;
                    _body.detectCollisions = true;
                }
                enabled = false;
            }
        }

        private void OnDisable()
        {
            if (_body != null)
            {
                _body.useGravity = true;
                _body.detectCollisions = true;
            }
        }
    }
}
