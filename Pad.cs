using System.Runtime.InteropServices;

namespace Laurel;

[Flags]
enum PadButton : ushort
{
    None = 0, Up = 1, Down = 2, Left = 4, Right = 8, Start = 0x10,
    LB = 0x100, RB = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000
}

// Xbox style controllers through XInput
sealed class Pad
{
    [StructLayout(LayoutKind.Sequential)]
    struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint index, out State state);

    const PadButton Directions = PadButton.Up | PadButton.Down | PadButton.Left | PadButton.Right;
    PadButton held;
    DateTime repeat;

    static PadButton Read()
    {
        try
        {
            for (uint i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out var s) != 0) continue;
                var b = (PadButton)s.Buttons;
                if (s.LeftX < -16000) b |= PadButton.Left;
                if (s.LeftX > 16000) b |= PadButton.Right;
                if (s.LeftY > 16000) b |= PadButton.Up;
                if (s.LeftY < -16000) b |= PadButton.Down;
                return b;
            }
        }
        catch (DllNotFoundException) { }
        return PadButton.None;
    }

    // what was just pressed, with directions repeating while held
    public PadButton Poll()
    {
        var now = Read();
        var pressed = now & ~held;
        if (pressed != 0) repeat = DateTime.Now.AddMilliseconds(400);
        else if ((now & Directions) != 0 && DateTime.Now >= repeat)
        {
            pressed = now & Directions;
            repeat = DateTime.Now.AddMilliseconds(110);
        }
        held = now;
        return pressed;
    }
}
