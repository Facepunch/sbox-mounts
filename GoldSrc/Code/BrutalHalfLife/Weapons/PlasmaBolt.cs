using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class PlasmaBolt : NpcProjectile
{
	internal const string SpriteAsset = "mount://bhl/valve/sprites/xspark1.spr";
	internal override string HitTag => "energybeam";

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || ModelMount is not { } mount ) return;
		AddSprite( GameObject, mount, "xspark1", Game.Random.Float( 0.35f, 0.45f ), Game.Random.Int( 245, 255 ) );

		var glow = new GameObject( GameObject, false, "Plasma glow" ) { NetworkMode = NetworkMode.Never };
		AddSprite( glow, mount, "colorparticle", 1.2f, Game.Random.Int( 140, 180 ) );
		glow.Enabled = true;
	}

	static void AddSprite( GameObject target, GameMount mount, string asset, float scale, int alpha )
	{
		if ( mount.GetIndexedSprite( asset ) is not { } sprite ) return;
		var frame = sprite.Animations[0].Frames[0].Texture;
		var renderer = target.AddComponent<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Additive = true;
		renderer.Size = new Vector2( frame.Width, frame.Height ) * scale;
		renderer.Color = new Color32( 255, 255, 255, (byte)alpha );
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) =>
		base.FlightTrace( start, end ).WithoutTags( "trigger" );

	internal override void HandleContact( SceneTraceResult hit )
	{
		var hitBody = hit.GameObject?.GetComponentInParent<IDamageable>() is not null;
		BaseCombatWeapon.ShootBullet( hit, Damage, 0, Shooter, GameObject, new TagSet { HitTag } );
		ShowImpact( hit.EndPosition, hit.Normal, hitBody );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowImpact( Vector3 position, Vector3 normal, bool hitBody )
	{
		if ( Application.IsDedicatedServer || ModelMount is not { } mount ) return;
		NpcAudio.Play( mount.NpcAudio.Find( $"weapons/ignite{Game.Random.Int( 1, 2 )}.wav" ), position,
			pitch: Game.Random.Int( 92, 104 ) * 0.01f, attenuation: 0.8f );
		if ( !hitBody && !WaterBody.Find( Scene, position ).IsValid() )
			StudioSparks.Emit( position + normal, 6 );
	}
}
