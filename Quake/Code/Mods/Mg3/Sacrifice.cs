namespace Quake.Mods.Mg3;

[Hide]
public sealed class Sacrifice : Component, Component.IDamageable
{
	[Property] public bool Protected { get; set; }
	[Property] public bool Floating { get; set; }
	[Property] public Model[] Gibs { get; set; }
	[Property] public string[] Sounds { get; set; }
	[Property] public Doo OnKilled { get; set; }
	public float Health { get; set; } = 100;
	public float MaxHealth => 100;

	private Transform anchor;
	private TimeSince age;
	private bool spent;

	protected override void OnStart()
	{
		anchor = LocalTransform;
		age = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Floating || !Networking.IsHost ) return;
		float step = System.MathF.Floor( age * 10 ) * 0.1f;
		LocalPosition = anchor.Position + Vector3.Up * (16 * System.MathF.Cos( step * 90 ));
		LocalRotation = anchor.Rotation * Rotation.FromYaw( 36 * (age + step) );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Protected || spent || hit.Damage <= 0 ) return;
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health <= 0 ) Activate( hit.Attacker );
	}

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || spent ) return;
		spent = true;
		var origin = new Transform( WorldPosition + Vector3.Down * 32 );
		foreach ( var model in Gibs )
		{
			if ( model is not { IsError: false } ) continue;
			var part = Gib.Throw( model, origin, -10, NetworkMode.Object );
			part.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Game.Random.Float( 10, 20 );
			if ( Networking.IsActive ) part.NetworkSpawn();
		}
		MapAudio.Play( Game.Random.FromArray( Sounds ), origin.Position );
		this.RunDoo( OnKilled, c => c.SetArgument( "user", user ) );
		GameObject.Destroy();
	}
}

[Hide]
public sealed class SacrificeCounter : Component
{
	[Property] public int Remaining { get; set; }
	[Property] public string[] Messages { get; set; }
	[Property] public CenterMessage Display { get; set; }
	[Property] public Doo OnComplete { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Remaining <= 0 ) return;
		Remaining--;
		if ( Messages is { Length: 10 } && user.IsValid() && user.GetComponent<PlayerController>().IsValid() )
			Announce( Messages[System.Math.Min( Remaining, 9 )] );
		if ( Remaining == 0 ) this.RunDoo( OnComplete, c => c.SetArgument( "user", user ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Announce( string text )
	{
		if ( !Application.IsHeadless && Display.IsValid() && !string.IsNullOrEmpty( text ) ) Display.Show( text );
	}
}
