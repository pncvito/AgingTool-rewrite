namespace AgingTool.Modules.Motion;

/// <summary>原插件的回零模式映射。Mode=0 是合法值，不能改写成 1。</summary>
internal static class LeadshineHomeMode
{
    public static int ForPulse(int mode) => mode switch
    {
        0 => 10,
        1 => 1,
        2 => 4,
        3 => 5,
        4 => 0,
        5 => 3,
        6 => 4,
        _ => -1,
    };

    public static int ForEtherCat(int mode, int dir, int motorType)
    {
        if (motorType == 0)
        {
            return ForPulse(mode);
        }

        if (motorType == 2)
        {
            return (mode, dir) switch
            {
                (3, 1) => 10,
                (3, 0) => 13,
                (2, 1) => 2,
                (2, 0) => 1,
                _ => -1,
            };
        }

        if (motorType == 5)
        {
            return (mode, dir) switch
            {
                (1, 1) => 25,
                (1, 0) => 28,
                (0, 1) => 18,
                (0, 0) => 17,
                _ => -1,
            };
        }

        if (motorType is 1 or 3 or 4 or 6 or 7 or 8 or 9)
        {
            return (mode, dir) switch
            {
                (1, 1) => 24,
                (1, 0) => 28,
                (0, 1) => 18,
                (0, 0) => 17,
                _ => -1,
            };
        }

        return -1;
    }

    public static ushort Direction(int dir) => dir == 1 ? (ushort)1 : (ushort)0;
}
