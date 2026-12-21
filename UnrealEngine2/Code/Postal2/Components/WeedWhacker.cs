using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class WeedWhacker : Chainsaw
{
	[Property] public Model Plant { get; set; }
	[Property] public GameObject Shreds { get; set; }
	[Property] public SoundFile ShredSound { get; set; }
	GameObject blade;
	Rotation rest;
	float angle;

	protected override float SwingMultiplier => 15;
	protected override string SwingDamageTag => BodyTag;
	protected override Vector3 BodyImpactPosition( SceneTraceResult hit ) => WorldPosition;

	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.GameObject?.GetComponentInParent<ModelRenderer>()?.Model != Plant )
		{
			base.Hit( hit );
			return;
		}
		ApplyHit( hit );
		Shred( hit.HitPosition, hit.Normal, Game.Random.Float( 0.96f, 1.04f ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Shred( Vector3 position, Vector3 normal, float pitch )
	{
		if ( Application.IsDedicatedServer ) return;
		var rotation = Rotation.LookAt( normal );
		WallImpact.Smoke.Clone( position, rotation );
		Shreds.Clone( position, rotation );
		if ( Sound.PlayFile( ShredSound, 1, pitch ) is { } sound && sound.IsValid() )
			sound.Position = Networking.IsActive ? WorldPosition : position;
	}

	protected override void RotateBlade( float speed ) =>
		angle = (angle + (45 + (1800 - 45) * speed) * Time.Delta) % 360;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !ViewModel.IsValid() ) return;
		if ( !blade.IsValid() )
		{
			var renderer = ViewModel.GetComponentInChildren<SkinnedModelRenderer>();
			renderer.CreateBoneObjects = true;
			blade = renderer.GetBoneObject( "attachment_saw" );
			if ( !blade.IsValid() ) return;
			rest = blade.LocalRotation;
			blade.Flags |= GameObjectFlags.ProceduralBone;
		}
		blade.LocalRotation = rest * Rotation.FromYaw( angle );
	}
}
