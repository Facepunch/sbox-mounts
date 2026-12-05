using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class AerosolPuff : NpcProjectile
{
	internal override float Lifetime => 0.24f;
	internal override string HitTag => "burn";

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "bhl" ) is not GameMount mount ) return;
		if ( mount.GetIndexedSprite( "smokeball2" ) is not { } sprite ) return;
		var frame = sprite.Animations[0].Frames[0].Texture;
		var visual = new GameObject( GameObject, true, "Aerosol spray" ) { NetworkMode = NetworkMode.Never };
		var renderer = visual.AddComponent<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Size = new Vector2( frame.Width, frame.Height ) * Game.Random.Float( 0.2f, 0.34f );
		renderer.Color = new Color32( 210, 210, 255, 105 );
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) =>
		base.FlightTrace( start, end ).WithoutTags( "trigger", "playerclip" );

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
	{
		if ( WaterBody.Find( Scene, position ).IsValid() ) return;
		base.OnImpact( victim, position, normal );
	}
}
