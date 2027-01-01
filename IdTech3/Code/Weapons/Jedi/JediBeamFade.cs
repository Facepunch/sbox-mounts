namespace IdTech3.jedi;

[Hide]
public sealed class JediBeamFade : Component
{
	public LineRenderer Line
	{
		get; set;
	}
	public Color Color { get; set; } = Color.White;
	public float Width { get; set; } = 6;
	public float Lifetime { get; set; } = .15f;
	private TimeSince age;
	protected override void OnEnabled() => age = 0;
	protected override void OnUpdate()
	{
		if ( !Line.IsValid() )
			return;
		float t = Math.Clamp( age / Math.Max( Lifetime, .001f ), 0, 1 );
		Line.Color = Color.WithAlpha( Color.a * (1 - t) );
		Line.Attributes.Set( "JkaEffectTint", new Vector4( Color.r * (1 - t), Color.g * (1 - t), Color.b * (1 - t), Color.a ) );
		Line.Width = .2f + (Width - .2f) * t;
	}
}
