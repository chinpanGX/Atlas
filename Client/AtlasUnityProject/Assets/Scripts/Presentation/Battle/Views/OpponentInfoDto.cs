using Atlas.Domain;

namespace Atlas.Presentation.Battle
{
    public record OpponentInfoDto
    {
        public string PachimonName;
        public int CurrentHpPercent;
        public float CurrentHpGauge;
        public StatusCondition Status;
        public string ConditionLine;
    }
}