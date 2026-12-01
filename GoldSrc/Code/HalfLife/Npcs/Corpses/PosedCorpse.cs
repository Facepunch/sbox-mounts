namespace GoldSrc.HalfLife;

[Hide]
public abstract class PosedCorpse : NpcCorpse
{
	internal virtual void ConfigureMapEntity( Bsp.Entity entity ) { }
	internal virtual float HealthFraction => 0.5f;
}
