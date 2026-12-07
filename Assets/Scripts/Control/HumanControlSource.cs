using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>Which keys a <see cref="HumanControlSource"/> listens to.</summary>
    public enum KeyScheme
    {
        Both = 0,     // WASD and arrow keys (single player)
        Wasd = 1,     // player 1 in split screen
        Arrows = 2    // player 2 in split screen
    }

    // Keyboard control for the boat.
    //   A / Left arrow   rudder to port (negative), D / Right arrow rudder to starboard (positive)
    //   W / Up arrow     ease the sheet: sail out / open (towards 1), S / Down arrow haul in: sail closed (towards 0)
    //   R                raises ResetRequested (if listenForReset)
    // With keys = Wasd or Arrows only that half of the bindings is used, so two players can share a keyboard.
    // Gamepad (any pad in single player; split screen: 1st pad player 1, 2nd pad player 2):
    //   left stick / d-pad left-right   rudder
    //   left trigger / d-pad up         ease the sheet, right trigger / d-pad down haul in
    //   Y                               reset (if listenForReset)
    public class HumanControlSource : MonoBehaviour, IBoatControlSource
    {
        public KeyScheme keys = KeyScheme.Both;
        public bool listenForReset = true;

        private const float RudderRate = 2f;      // rudder units per second
        private const float SheetRate = 0.5f;     // sheet units per second
        private const float InitialSheet = 0.5f;

        public event Action ResetRequested;

        private float rudder;
        private float sheet = InitialSheet;
        private BoatControls cached;
        private bool resetWasHeld;

        private void Awake()
        {
            cached = new BoatControls { rudder = 0f, sheet = InitialSheet };
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            bool left = IsLeftHeld();
            bool right = IsRightHeld();
            float rudderTarget = 0f;
            if (left && !right) rudderTarget = -1f;
            else if (right && !left) rudderTarget = 1f;

            float sheetDir = 0f;
            if (IsSheetEaseHeld()) sheetDir += 1f;
            if (IsSheetHaulHeld()) sheetDir -= 1f;

            // gamepad: the stick sets the rudder in proportion, the triggers move the sheet at their pressure
            PadReading pad;
            bool padReset = false;
            if (KeyInput.TryReadPad(keys, out pad))
            {
                if (Mathf.Abs(pad.steer) > Mathf.Abs(rudderTarget)) rudderTarget = pad.steer;
                sheetDir = Mathf.Clamp(sheetDir + pad.sheet, -1f, 1f);
                padReset = listenForReset && pad.reset;
            }

            rudder = Mathf.MoveTowards(rudder, rudderTarget, RudderRate * dt);
            sheet = Mathf.Clamp01(sheet + sheetDir * SheetRate * dt);

            bool reset = IsResetHeld() || padReset;
            if (reset && !resetWasHeld)
            {
                Action handler = ResetRequested;
                if (handler != null) handler();
            }
            resetWasHeld = reset;

            cached = new BoatControls { rudder = rudder, sheet = sheet };
        }

        public BoatControls GetControls()
        {
            return cached;
        }

        private bool IsLeftHeld() { return Held(GameKey.A, GameKey.Left); }
        private bool IsRightHeld() { return Held(GameKey.D, GameKey.Right); }
        private bool IsSheetEaseHeld() { return Held(GameKey.W, GameKey.Up); }
        private bool IsSheetHaulHeld() { return Held(GameKey.S, GameKey.Down); }
        private bool IsResetHeld() { return listenForReset && KeyInput.IsHeld(GameKey.R); }

        // wasd: the key used by the WASD scheme; arrow: the one used by the arrow scheme
        private bool Held(GameKey wasd, GameKey arrow)
        {
            bool useWasd = keys != KeyScheme.Arrows;
            bool useArrows = keys != KeyScheme.Wasd;
            return (useWasd && KeyInput.IsHeld(wasd)) || (useArrows && KeyInput.IsHeld(arrow));
        }
    }
}
