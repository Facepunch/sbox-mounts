namespace WorldAtWar;

public enum PowerUpKind { MaxAmmo, InstaKill, DoublePoints, Nuke, Carpenter }

/// <summary>Something good that a zombie leaves behind. Whoever walks into it takes it for everyone.</summary>
[Hide]
public sealed class PowerUp : Component
{
	const float Lifetime = 26.5f, BlinkTime = 11, TakeDistance = 60, Height = 40, TurnSpeed = 120;
	const string GlowEffect = "misc/fx_zombie_powerup_on", TakeEffect = "misc/fx_zombie_powerup_grab";

	[Property] public PowerUpKind Kind { get => (PowerUpKind)SentKind; set => SentKind = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentKind { get; set; }

	TimeSince _age;
	ModelRenderer _shape;
	SoundHandle _hum;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static Color Glow => new( 0.35f, 1, 0.3f );

	internal string Name => Kind switch { PowerUpKind.MaxAmmo => "Max Ammo", PowerUpKind.InstaKill => "Insta-Kill", PowerUpKind.DoublePoints => "Double Points", PowerUpKind.Carpenter => "Carpenter", _ => "Nuke" };

	static string ModelOf( PowerUpKind kind ) => kind switch { PowerUpKind.MaxAmmo => "zombie_ammocan", PowerUpKind.InstaKill => "zombie_skull", PowerUpKind.DoublePoints => "zombie_x2_icon", PowerUpKind.Carpenter => "zombie_carpenter", _ => "zombie_bomb" };

	internal static void Drop( Scene scene, Vector3 position, PowerUpKind kind )
	{
		var thing = scene.CreateObject();
		thing.Name = kind.ToString();
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldPosition = position + Vector3.Up * Height;
		thing.AddComponent<PowerUp>().Kind = kind;
		thing.NetworkSpawn();
	}

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer ) return;
		var visual = new GameObject( GameObject, true, "Shape" );
		visual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_shape = visual.AddComponent<ModelRenderer>( false );
		var light = visual.AddComponent<PointLight>();
		light.LightColor = Glow * 2 * MapColors.LightShare;
		light.Radius = 120;
		light.Shadows = false;
		_ = Show();
		Mount?.Pictures?.Prepare( TakeEffect );
		EffectSystem.PlayOn( Scene, GlowEffect, () => this.IsValid() ? new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) ) : null );
		Mount?.Sounds?.PlayAt( "spawn_powerup", WorldPosition );
		_hum = Mount?.Sounds?.Play( "spawn_powerup_loop", GameObject, Vector3.Zero );
	}

	async Task Show()
	{
		if ( Mount?.FindModel( ModelOf( Kind ) ) is not { } path ) return;
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( !_shape.IsValid() || !model.IsValid() || model.IsError ) return;
		_shape.Model = model;
		_shape.Tint = Glow;
		_shape.Enabled = true;
	}

	protected override void OnUpdate()
	{
		if ( _shape.IsValid() )
		{
			_shape.WorldRotation = Rotation.FromYaw( _age * TurnSpeed );
			// Blinks before it goes away
			if ( _shape.Model.IsValid() ) _shape.Enabled = _age < Lifetime - BlinkTime || _age * 4 % 1 < 0.6f;
		}
		if ( !Networking.IsHost ) return;
		if ( _age > Lifetime ) GameObject.Destroy();
		else if ( ZombiesMode.Alive( Scene ).FirstOrDefault( x => (x.WorldPosition + Vector3.Up * Height).Distance( WorldPosition ) < TakeDistance ) is { } taker )
		{
			ZombiesMode.Current?.Take( Kind, taker );
			Sparkle();
			GameObject.Destroy();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Sparkle() => EffectSystem.Play( Scene, TakeEffect, WorldPosition );

	protected override void OnDestroy() => _hum?.Stop();
}
