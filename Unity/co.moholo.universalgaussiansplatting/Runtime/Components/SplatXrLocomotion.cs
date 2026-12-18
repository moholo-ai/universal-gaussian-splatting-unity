// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting
{
    /// <summary>
    /// Thumbstick navigation for VR and AR (passthrough): the left stick moves (head-relative, on the horizontal plane), the right stick
    /// turns (snap or smooth, about the head so the viewer stays in place), the right stick click returns to where the session started.
    /// Put it on the XR rig root (the XR Origin, or the camera's parent); it moves that transform. In AR this moves the virtual content
    /// relative to the room, exactly as walking does in VR. Reads the controllers through UnityEngine.XR.InputDevices (no package
    /// dependency); without the XR module or without controllers it does nothing. It never touches what the splat renderer draws.
    /// </summary>
    [AddComponentMenu("Moholo/XR Thumbstick Locomotion")]
    [DisallowMultipleComponent]
    public sealed class SplatXrLocomotion : MonoBehaviour
    {
        public enum Hand { Left, Right }
        public enum TurnMode { Snap, Smooth }

        [Tooltip("The transform that is moved and turned. Empty = this transform (put the component on the XR Origin / camera rig root).")]
        public Transform rig;
        [Tooltip("The headset camera. Empty = Camera.main.")]
        public Transform head;
        [Tooltip("Stick that moves.")]
        public Hand moveStick = Hand.Left;
        [Tooltip("Stick that turns.")]
        public Hand turnStick = Hand.Right;
        [Tooltip("Walking speed at full stick deflection, metres per second.")]
        [Min(0f)] public float moveSpeed = 1.4f;
        public TurnMode turnMode = TurnMode.Snap;
        [Tooltip("Degrees per snap turn.")]
        [Range(5f, 90f)] public float snapAngle = 30f;
        [Tooltip("Degrees per second at full deflection (smooth turn).")]
        [Min(0f)] public float smoothTurnSpeed = 90f;
        [Tooltip("Stick values below this are ignored.")]
        [Range(0f, 0.5f)] public float deadZone = 0.15f;
        [Tooltip("Turn-stick up/down moves up and down (fly); off = vertical stays fixed.")]
        public bool verticalOnTurnStick;
        [Tooltip("Turn-stick click returns the rig to its pose at start.")]
        public bool clickToReset = true;

        Vector3 m_StartPos; Quaternion m_StartRot;
#if MOHOLO_XR_MODULE
        bool m_SnapLatch, m_ClickWas;
#endif

        void Start()
        {
            if (rig == null) rig = transform;
            m_StartPos = rig.position; m_StartRot = rig.rotation;
        }

        /// <summary>Back to the rig's pose at start.</summary>
        public void ResetPose() { if (rig != null) { rig.position = m_StartPos; rig.rotation = m_StartRot; } }

        void Update()
        {
#if MOHOLO_XR_MODULE
            if (rig == null) rig = transform;
            Transform h = head != null ? head : (Camera.main != null ? Camera.main.transform : null);
            if (h == null) return;
            float dt = Time.deltaTime;

            // move: stick in the head's horizontal frame
            Vector2 m = Stick(moveStick);
            if (m.magnitude > deadZone)
            {
                Vector3 fw = h.forward; fw.y = 0f;
                if (fw.sqrMagnitude < 1e-6f) { fw = h.up; fw.y = 0f; }   // looking straight down: the top of the head is forward
                fw.Normalize();
                Vector3 rt = new Vector3(fw.z, 0f, -fw.x);
                rig.position += (fw * m.y + rt * m.x) * (moveSpeed * dt);
            }

            // turn about the head (the viewer does not slide sideways when turning)
            Vector2 t = Stick(turnStick);
            float turn = 0f;
            if (turnMode == TurnMode.Snap)
            {
                if (Mathf.Abs(t.x) > 0.7f && !m_SnapLatch) { turn = Mathf.Sign(t.x) * snapAngle; m_SnapLatch = true; }
                else if (Mathf.Abs(t.x) < 0.3f) m_SnapLatch = false;
            }
            else if (Mathf.Abs(t.x) > deadZone) turn = t.x * smoothTurnSpeed * dt;
            if (turn != 0f) rig.RotateAround(h.position, Vector3.up, turn);

            if (verticalOnTurnStick && Mathf.Abs(t.y) > Mathf.Max(deadZone, 0.25f)) rig.position += Vector3.up * (t.y * moveSpeed * dt);

            if (clickToReset)
            {
                bool c = Click(turnStick);
                if (c && !m_ClickWas) ResetPose();
                m_ClickWas = c;
            }
#endif
        }

#if MOHOLO_XR_MODULE
        static UnityEngine.XR.InputDevice Device(Hand hand)
        {
            return UnityEngine.XR.InputDevices.GetDeviceAtXRNode(hand == Hand.Left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand);
        }
        static Vector2 Stick(Hand hand)
        {
            var d = Device(hand); Vector2 v;
            return d.isValid && d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis, out v) ? v : Vector2.zero;
        }
        static bool Click(Hand hand)
        {
            var d = Device(hand); bool v;
            return d.isValid && d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out v) && v;
        }
#endif
    }
}
