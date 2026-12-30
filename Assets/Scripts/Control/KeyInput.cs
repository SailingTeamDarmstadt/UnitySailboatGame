namespace SailSim
{
    /// <summary>Keys the game reads, independent of the active input backend.</summary>
    public enum GameKey
    {
        A, D, W, S, R, H, B, N, T,
        Left, Right, Up, Down,
        Digit1, Digit2, Digit3,
        Escape
    }

    /// <summary>Gamepad buttons the menus and HUD read (Xbox names: Menu, View, Y).</summary>
    public enum PadButton
    {
        Start,    // Menu / ☰: pause and settings, like Esc
        Select,   // View / ⧉: hide the HUD, like H
        North,    // Y: restart, like R
        West      // X: restart in new random conditions, like T
    }

    /// <summary>One player's gamepad, as boat inputs.</summary>
    public struct PadReading
    {
        public float steer;   // -1..1 rudder target, positive = starboard
        public float sheet;   // -1..1 sheet rate, positive = ease out
        public bool reset;
    }

    /// <summary>
    /// Keyboard (and gamepad) polling that works with both the Input System package and the legacy Input Manager
    /// (the project enables both).
    /// </summary>
    public static class KeyInput
    {
#if ENABLE_INPUT_SYSTEM
        public static bool IsHeld(GameKey key)
        {
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return false;
            switch (key)
            {
                case GameKey.A: return kb.aKey.isPressed;
                case GameKey.D: return kb.dKey.isPressed;
                case GameKey.W: return kb.wKey.isPressed;
                case GameKey.S: return kb.sKey.isPressed;
                case GameKey.R: return kb.rKey.isPressed;
                case GameKey.H: return kb.hKey.isPressed;
                case GameKey.B: return kb.bKey.isPressed;
                case GameKey.N: return kb.nKey.isPressed;
                case GameKey.T: return kb.tKey.isPressed;
                case GameKey.Left: return kb.leftArrowKey.isPressed;
                case GameKey.Right: return kb.rightArrowKey.isPressed;
                case GameKey.Up: return kb.upArrowKey.isPressed;
                case GameKey.Down: return kb.downArrowKey.isPressed;
                case GameKey.Digit1: return kb.digit1Key.isPressed || kb.numpad1Key.isPressed;
                case GameKey.Digit2: return kb.digit2Key.isPressed || kb.numpad2Key.isPressed;
                case GameKey.Digit3: return kb.digit3Key.isPressed || kb.numpad3Key.isPressed;
                case GameKey.Escape: return kb.escapeKey.isPressed;
            }
            return false;
        }
#else
        public static bool IsHeld(GameKey key)
        {
            switch (key)
            {
                case GameKey.A: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.A);
                case GameKey.D: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.D);
                case GameKey.W: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.W);
                case GameKey.S: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.S);
                case GameKey.R: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.R);
                case GameKey.H: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.H);
                case GameKey.B: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.B);
                case GameKey.N: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.N);
                case GameKey.T: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.T);
                case GameKey.Left: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.LeftArrow);
                case GameKey.Right: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.RightArrow);
                case GameKey.Up: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.UpArrow);
                case GameKey.Down: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.DownArrow);
                case GameKey.Digit1: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.Alpha1) || UnityEngine.Input.GetKey(UnityEngine.KeyCode.Keypad1);
                case GameKey.Digit2: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.Alpha2) || UnityEngine.Input.GetKey(UnityEngine.KeyCode.Keypad2);
                case GameKey.Digit3: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.Alpha3) || UnityEngine.Input.GetKey(UnityEngine.KeyCode.Keypad3);
                case GameKey.Escape: return UnityEngine.Input.GetKey(UnityEngine.KeyCode.Escape);
            }
            return false;
        }
#endif

        /// <summary>
        /// True while <paramref name="button"/> is held on any connected gamepad (menus and HUD are
        /// shared, so every pad may open them).
        /// </summary>
        public static bool IsPadHeld(PadButton button)
        {
#if ENABLE_INPUT_SYSTEM
            var pads = UnityEngine.InputSystem.Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
            {
                UnityEngine.InputSystem.Gamepad pad = pads[i];
                switch (button)
                {
                    case PadButton.Start: if (pad.startButton.isPressed) return true; break;
                    case PadButton.Select: if (pad.selectButton.isPressed) return true; break;
                    case PadButton.North: if (pad.buttonNorth.isPressed) return true; break;
                    case PadButton.West: if (pad.buttonWest.isPressed) return true; break;
                }
            }
#endif
            return false;
        }

        /// <summary>True if at least one gamepad is connected (in a browser: after its first button press).</summary>
        public static bool AnyGamepad
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                return UnityEngine.InputSystem.Gamepad.all.Count > 0;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// The gamepad a player with <paramref name="scheme"/> uses: Both (single player) any pad,
        /// Wasd (split-screen player 1) the first pad, Arrows (player 2) the second.
        /// </summary>
        public static bool TryReadPad(KeyScheme scheme, out PadReading reading)
        {
            reading = default(PadReading);
#if ENABLE_INPUT_SYSTEM
            var pads = UnityEngine.InputSystem.Gamepad.all;
            UnityEngine.InputSystem.Gamepad pad = null;
            switch (scheme)
            {
                case KeyScheme.Both: pad = UnityEngine.InputSystem.Gamepad.current; break;
                case KeyScheme.Wasd: if (pads.Count > 0) pad = pads[0]; break;
                case KeyScheme.Arrows: if (pads.Count > 1) pad = pads[1]; break;
            }
            if (pad == null) return false;

            // the stick has the Input System's default radial deadzone
            float steer = pad.leftStick.ReadValue().x;
            if (pad.dpad.left.isPressed) steer -= 1f;
            if (pad.dpad.right.isPressed) steer += 1f;

            // left trigger / d-pad up ease the sail out, right trigger / d-pad down haul it in
            float sheet = pad.leftTrigger.ReadValue() - pad.rightTrigger.ReadValue();
            if (pad.dpad.up.isPressed) sheet += 1f;
            if (pad.dpad.down.isPressed) sheet -= 1f;

            reading.steer = UnityEngine.Mathf.Clamp(steer, -1f, 1f);
            reading.sheet = UnityEngine.Mathf.Clamp(sheet, -1f, 1f);
            reading.reset = pad.buttonNorth.isPressed;
            return true;
#else
            return false;
#endif
        }

        /// <summary>Mouse position in screen pixels (origin bottom-left), or false if there is no mouse.</summary>
        public static bool TryGetMousePosition(out UnityEngine.Vector2 pos)
        {
#if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) { pos = UnityEngine.Vector2.zero; return false; }
            pos = mouse.position.ReadValue();
            return true;
#else
            UnityEngine.Vector3 p = UnityEngine.Input.mousePosition;
            pos = new UnityEngine.Vector2(p.x, p.y);
            return true;
#endif
        }
    }
}
