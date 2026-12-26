namespace ModernWarfareTwo;

/// <summary>A light that someone left where they want to start their next life. Enemies can put it out.</summary>
[Title( "Modern Warfare 2 Tactical Insertion" ), Category( "Modern Warfare 2" ), Icon( "flare" )]
public sealed class Marker : Component, Component.IDamageable
{
	const string Glow = "misc/flare_ambient_green", EnemyGlow = "misc/flare_ambient";

	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	LiveEffect _light;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal static Marker Put( Scene scene, Guid owner, Vector3 at, float yaw )
	{
		foreach ( var old in scene.GetAllComponents<Marker>().Where( x => x.Owner == owner ).ToArray() ) old.GameObject.Destroy();
		var thing = scene.CreateObject( false );
		thing.Name = "Tactical Insertion";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( EnemySoldier.PassableTag );
		var ground = scene.Trace.Ray( at + Vector3.Up * 16, at + Vector3.Down * 400 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run();
		thing.WorldTransform = new Transform( ground.Hit ? ground.HitPosition + Vector3.Up : at, Rotation.FromYaw( yaw ) );
		var box = thing.AddComponent<BoxCollider>();
		(box.Scale, box.Center) = (new Vector3( 8, 8, 8 ), Vector3.Up * 4);
		var mark = thing.AddComponent<Marker>();
		mark.Owner = owner;
		thing.Enabled = true;
		thing.NetworkSpawn();
		return mark;
	}

	/// <summary>Someone starts here now, which works once.</summary>
	internal Vector3 Take()
	{
		var at = WorldPosition + Vector3.Up;
		GameObject.Destroy();
		return at;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || damage.Tags.Contains( "explosion" ) || Match.Current?.AreEnemies( Owner, damage.Attacker ) != true ) return;
		Match.Current?.BrokeMark( Match.FighterOf( damage.Attacker ) );
		GameObject.Destroy();
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		bool enemy = Match.Current?.AreEnemies( Match.MyId, Match.Current.BodyOf( Owner ) ) == true;
		_light = EffectSystem.PlayOn( Scene, enemy ? EnemyGlow : Glow, () => this.IsValid() ? WorldTransform : null );
		_ = Show();
	}

	async Task Show()
	{
		if ( Mount?.FindModel( "weapon_light_stick_tactical_green" ) is { } path && await ModelLoader.LoadPreparedAsync( path ) is { IsValid: true, IsError: false } model && this.IsValid() ) AddComponent<ModelRenderer>().Model = model;
	}
}
