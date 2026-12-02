namespace Source1.JabroniBrawl;

[Hide]
public sealed class HandGunStartle : Component
{
	const float Duration = 10;

	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }

	PlayerController _player;
	System.IDisposable _updateInput;
	System.IDisposable _fixedInput;

	internal static void Apply( PlayerController player )
	{
		if ( !Networking.IsHost || !player.IsValid() || Npcs.HealthOf( player.GameObject ) is { Health: <= 0 } ) return;
		var effect = player.GameObject.Children.Select( child => child.GetComponent<HandGunStartle>() )
			.FirstOrDefault( value => value.IsValid() );
		if ( effect.IsValid() ) effect.Ends = Duration;
		else
		{
			var go = new GameObject( player.GameObject, false, "Hand Gun startle" );
			effect = go.AddComponent<HandGunStartle>();
			effect.Ends = Duration;
			go.Enabled = true;
			go.NetworkSpawn();
		}

		if ( player.GetComponent<BaseInventoryComponent>() is { ActiveItem: { IsValid: true } item } inventory )
		{
			inventory.Drop( item );
			if ( item.IsValid() && item.Inventory != inventory && item.GetComponent<Rigidbody>() is { IsProxy: false } body )
			{
				body.Velocity = new Vector3( Game.Random.Float( -65, 65 ),
					Game.Random.Float( -65, 65 ), Game.Random.Float( 125, 250 ) );
			}
		}

		effect.PlayReaction();
	}

	protected override void OnEnabled()
	{
		_player = GameObject.Parent?.GetComponent<PlayerController>();
		_updateInput = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, SuppressInput, nameof( HandGunStartle ), "Block interaction while startled" );
		_fixedInput = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, SuppressInput, nameof( HandGunStartle ), "Block movement while startled" );
	}

	void SuppressInput()
	{
		if ( Ends <= 0 || _player is not { IsValid: true, UseInputControls: true, IsProxy: false } ) return;
		Input.AnalogMove = Vector3.Zero;
		Input.Clear( "jump" );
		Input.Clear( "attack1" );
		Input.Clear( "attack2" );
		Input.Clear( "reload" );
		Input.Clear( "use" );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && (Ends <= 0 || !_player.IsValid() || Npcs.HealthOf( _player.GameObject ) is { Health: <= 0 }) )
			GameObject.Destroy();
	}

	protected override void OnDisabled()
	{
		_updateInput?.Dispose();
		_fixedInput?.Dispose();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayReaction()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "JB.Startled", Mount.GameId ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}
}
