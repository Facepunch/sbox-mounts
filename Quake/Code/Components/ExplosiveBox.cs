namespace Quake;

[Hide]
public sealed class ExplosiveBox : Component, Component.IDamageable
{
	[Property] public string Sound { get; set; }
	[Property] public string Sprite { get; set; }
	[Property] public bool Brush { get; set; }
	[Property] public Doo OnExplode { get; set; }
	[Property] public Component TargetHost { get; set; }
	[Sync] public float Health { get; set; } = 20;

	protected override void OnStart()
	{
		if ( Brush || !Networking.IsHost || GetComponent<ModelRenderer>()?.Model is not { } model ) return;
		var start = WorldPosition + Vector3.Up * 2;
		var ground = Scene.Trace.Box( model.Bounds, start, start + Vector3.Down * 256 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( ground.Hit && !ground.StartedSolid )
		{
			if ( start.z - ground.EndPosition.z > 250 ) GameObject.Destroy();
			else WorldPosition = ground.EndPosition;
		}
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || hit.Damage <= 0 ) return;
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health > 0 ) return;

		Detonate( hit.Attacker );
	}

	private async void Detonate( GameObject attacker )
	{
		if ( Brush )
		{
			await GameTask.DelaySeconds( 0.15f );
			if ( !this.IsValid() || GameObject.IsDestroyed ) return;
			if ( GetComponent<ModelCollider>() is { } collider ) collider.Enabled = false;
		}
		var origin = WorldPosition;
		Blast.Damage( this, GameObject, origin, 160, this );
		if ( Sound is not null ) MapAudio.Play( Sound, origin );
		if ( Sprite is not null ) Blast.Show( Sprite, Brush ? origin : origin + Vector3.Up * 32 );
		if ( TargetHost.IsValid() ) TargetHost.RunDoo( OnExplode, c => c.SetArgument( "user", attacker.IsValid() ? attacker : GameObject ) );
		GameObject.Destroy();
	}
}
