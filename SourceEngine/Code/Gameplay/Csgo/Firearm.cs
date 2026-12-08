namespace Source1.Csgo;

public class Firearm : BulletWeapon
{
	[Property] public Vector2? AlternateSpread { get; set; }
	protected virtual bool AlternateMode => IsZoomed || Silenced || BurstMode;

	public override Vector2 CurrentSpread => AlternateMode && AlternateSpread is { } spread
		? (spread + Ballistics.SpreadGrowth * SpreadBloom) * SpreadScale
		: base.CurrentSpread;

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread ) =>
		TraceVolley( count, spread, Ballistics.Damage, Setup.Data?.RangeModifier ?? 1 );
}
