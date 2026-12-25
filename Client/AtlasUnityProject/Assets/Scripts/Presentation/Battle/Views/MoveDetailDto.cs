namespace Atlas.Presentation.Battle
{
    public sealed record MoveDetailDto
    {
        public string Name;
        public string PowerText;
        public string AccuracyText;
        // 追加効果も優先度も無い技は空文字。
        public string Description;
    }
}
