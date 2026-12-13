namespace Quake;

[Hide]
public sealed class SpinningOrb : Component
{
	[Property] public Angles Rate { get; set; } = new( 100, 200, 300 );
	protected override void OnUpdate()
	{
		if ( Application.IsHeadless ) return;
		float t = Time.Now;
		LocalRotation = Rotation.From( Rate * t );
	}
}
