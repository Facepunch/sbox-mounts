using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class HyperblasterBolt : NpcProjectile
{
	internal const string ModelAsset = "mount://bhl/bhl_v3/models/bolt.mdl.vmdl";
	internal override string HitTag => "nevergib";

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || ModelMount is not { } mount ) return;
		var model = Model.Load( ModelPath );
		if ( model.IsValid() && !model.IsError )
		{
			var renderer = GameObject.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.SetBodyGroup( "bolt", 3 );
		}

		ProjectileTrail.Attach( GameObject, mount, "Hyperblaster trail", "zbeam3", 0.1f, 1, new Color32( 234, 88, 0, 180 ) );
		if ( mount.GetIndexedSprite( "colorparticle" ) is not { } glow ) return;
		var frame = glow.Animations[0].Frames[0].Texture;
		var sprite = GameObject.AddComponent<SpriteRenderer>();
		sprite.Sprite = glow;
		sprite.Additive = true;
		sprite.Size = new Vector2( frame.Width, frame.Height );
		sprite.Color = new Color32( 241, 120, 56, 255 );
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) => base.FlightTrace( start, end ).WithoutTags( "trigger" );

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
		NpcAudio.Play( mount.NpcAudio.Find( "common/flamehit.wav" ), position, attenuation: 0.8f );
		if ( !hitBody && !WaterBody.Find( Scene, position ).IsValid() )
			StudioSparks.Emit( position + normal, 6 );
	}
}
