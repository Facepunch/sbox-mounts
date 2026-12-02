using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

[Hide]
public sealed class FallingCorpse : NpcCorpse
{
	internal override string LoopSequence => "death_loop";
	internal override string FinalSequence => "death_end";
	internal override bool WaitForFloor => true;
}
