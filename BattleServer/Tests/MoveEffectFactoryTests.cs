using Atlas.BattleCore;
using Atlas.BattleServer.Battle;
using Atlas.MasterData.Enums;
using Atlas.MasterData.Models;

namespace Atlas.BattleServer.Tests
{
    public class MoveEffectFactoryTests
    {
        private static MoveEffectsData Row(MoveEffectKind effect, int param) =>
            new() { MoveEffectId = 1, MoveId = 1, Effect = effect, Param = param };

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void Create_RaiseCriticalStage_UsesParam(int param)
        {
            var effect = MoveEffectFactory.Create(Row(MoveEffectKind.RaiseCriticalStage, param));

            Assert.Equal(new RaiseCriticalStageEffect(param), effect);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(4)]
        public void Create_OutOfRangeParam_Throws(int param)
        {
            Assert.Throws<InvalidOperationException>(() => MoveEffectFactory.Create(Row(MoveEffectKind.RaiseCriticalStage, param)));
        }

        [Fact]
        public void Create_UnsupportedEffect_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => MoveEffectFactory.Create(Row((MoveEffectKind)999, 1)));
        }
    }
}
