namespace Abi.LevelCdn
{
    /// <summary>
    /// Các level đầu (1..bakedOnlyMaxLevel trong LevelCdnSettings) luôn chơi bản bake để data khớp code của bản app,
    /// thường là dải tutorial. Hàm thuần để test.
    /// </summary>
    public static class LevelSourceRule
    {
        public static bool IsBakedOnly(int sourceLevel, int bakedOnlyMaxLevel)
        {
            return sourceLevel >= 1 && sourceLevel <= bakedOnlyMaxLevel;
        }
    }
}
