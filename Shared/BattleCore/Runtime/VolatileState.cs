namespace Atlas.BattleCore
{
    public enum VolatileCondition
    {
        Confusion,
        LeechSeed,
        Bind,
    }

    // 交代すると消える状態。消すときは中身を戻さず、新しいものに置き換える。
    public sealed class VolatileState
    {
        public StatStages Stages { get; private set; } = new();
        public int? ConfusionLeft { get; internal set; }
        public bool Seeded { get; internal set; }
        public int? BindLeft { get; internal set; }
        public bool MustRecharge { get; internal set; }
        public int ProtectChain { get; internal set; }
        public int TurnsOnField { get; internal set; }
        public bool LastMoveFailed { get; internal set; }
        public bool Flinched { get; internal set; }
        public bool Protecting { get; internal set; }
        public bool TookMoveDamage { get; internal set; }
        public bool StageRaised { get; internal set; }
        public bool StageLowered { get; internal set; }

        internal VolatileState Clone()
        {
            var copy = (VolatileState)MemberwiseClone();
            copy.Stages = Stages.Clone();
            return copy;
        }

        internal void ClearTurnFlags()
        {
            // まもるが成功しなかったターンで、続けた回数は途切れる。
            if (!Protecting)
            {
                ProtectChain = 0;
            }

            Flinched = false;
            Protecting = false;
            TookMoveDamage = false;
            StageRaised = false;
            StageLowered = false;
        }
    }
}
