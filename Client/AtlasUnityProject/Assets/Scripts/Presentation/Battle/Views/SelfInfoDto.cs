using Atlas.Domain;

namespace Atlas.Presentation.Battle
{
    public record SelfInfoDto
    {
        public string PachimonName;
        public int CurrentHp;
        public int MaxHp;
        public float CurrentHpGauge;
        public StatusCondition Status;
        public string ConditionLine;
    }
}