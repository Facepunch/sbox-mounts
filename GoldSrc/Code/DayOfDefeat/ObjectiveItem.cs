using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Objective Item" ), Category( "Day of Defeat" )]
public sealed class ObjectiveItem : MapEntity
{
	[Property] public string Group { get; set; }
	[Property] public ObjectiveTeam DefendingTeam { get; set; }
	[Property] public float CarrySpeed { get; set; } = 0.5f;
	[Property] public float ReturnTime { get; set; } = 60;
	[Property] public bool ReturnOnTouch { get; set; } = true;
	[Property] public ModelRenderer Renderer { get; set; }
	[Property] public SoundEvent PickupSound { get; set; }
	[Property] public SoundEvent DropSound { get; set; }
	[Property] public SoundEvent ReturnSound { get; set; }
	[Property] public SoundEvent CaptureSound { get; set; }
	[Property] public string HudSprite { get; set; }
	[Property] public string CarrierSprite { get; set; }

	[Sync( SyncFlags.FromHost )] public DayOfDefeatPlayer Carrier { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Consumed { get; private set; }
	[Sync( SyncFlags.FromHost )] Vector3 PositionOffset { get; set; }

	Vector3 _home, _velocity, _lastCarrierPosition;
	TimeUntil _nextTouch, _canTouch, _returnAt;
	bool _dropped, _settled;
	GameObject _icon;

	protected override void OnStart() => _home = LocalPosition;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) LocalPosition = _home + PositionOffset;
		if ( Renderer.IsValid() ) Renderer.Enabled = !Consumed && !Carrier.IsValid();
		UpdateCarrierIcon();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !CanTrigger || !RoundState.IsPlaying( Map ) || Consumed ) return;
		if ( Carrier is { IsValid: true } carrier )
		{
			var player = carrier.GetComponent<PlayerController>();
			if ( !carrier.Active || !player.IsValid() || MapState.PlayerVitals( player ) is not { Health: > 0 } )
				Drop( carrier );
			else
				_lastCarrierPosition = CarryPosition( player );
			return;
		}

		if ( !ReferenceEquals( Carrier, null ) ) Return();
		if ( _dropped && _returnAt <= 0 ) Return();
		if ( !_settled ) Move();
		if ( _canTouch > 0 || _nextTouch > 0 ) return;
		_nextTouch = 0.1f;

		foreach ( var candidate in Scene.GetAllComponents<DayOfDefeatPlayer>() )
		{
			if ( candidate.Team is not (ObjectiveTeam.Allies or ObjectiveTeam.Axis) || candidate.CarriedObjective.IsValid() ||
				candidate.GetComponent<PlayerController>() is not { Active: true } player ||
				MapState.PlayerVitals( player ) is not { Health: > 0 } ||
				!player.BodyBox( System.MathF.Abs( player.WorldTransform.UniformScale ) ).Grow( 1 ).Contains( WorldPosition - player.WorldPosition ) ||
				!IsMasterTriggered( player.GameObject ) ) continue;

			if ( candidate.Team == DefendingTeam )
			{
				if ( !_dropped || !ReturnOnTouch ) continue;
				Return();
			}
			else
			{
				Carrier = candidate;
				candidate.CarriedObjective = this;
				_lastCarrierPosition = CarryPosition( player );
				_dropped = false;
				Play( PickupSound, _lastCarrierPosition );
				Fire( OnTrigger, player.GameObject );
			}
			return;
		}
	}

	internal void Drop( DayOfDefeatPlayer participant )
	{
		if ( !Networking.IsHost || Carrier != participant ) return;
		var player = participant.GetComponent<PlayerController>( true );
		var direction = player.IsValid() ? player.EyeTransform.Forward : Vector3.Zero;
		var origin = player.IsValid() ? CarryPosition( player ) : _lastCarrierPosition;
		var target = origin + direction * 20;
		var clear = Scene.Trace.Ray( origin, target ).WithoutTags( "trigger", "npc", "player", "playercontroller" ).Run();
		WorldPosition = clear.EndPosition;
		PositionOffset = LocalPosition - _home;
		_velocity = direction * 400 + (player.IsValid() ? player.Velocity : Vector3.Zero);
		_settled = false;
		_dropped = true;
		_canTouch = 1;
		_returnAt = ReturnTime;
		ClearCarrier();
		Play( DropSound, WorldPosition );
	}

	internal void Consume( DayOfDefeatPlayer participant )
	{
		if ( !Networking.IsHost || Carrier != participant ) return;
		Play( CaptureSound, _lastCarrierPosition );
		Consumed = true;
		ClearCarrier();
	}

	internal void ResetForScoreEvent()
	{
		if ( !CanTrigger || !IsMasterTriggered( GameObject ) ) return;
		Consumed = false;
		Return();
	}

	internal void ResetRound()
	{
		Consumed = false;
		Return( playSound: false );
	}

	void Return( bool playSound = true )
	{
		ClearCarrier();
		PositionOffset = Vector3.Zero;
		LocalPosition = _home;
		_velocity = Vector3.Zero;
		_dropped = _settled = false;
		_canTouch = 1;
		if ( playSound ) Play( ReturnSound, WorldPosition );
	}

	void Move()
	{
		_velocity += Scene.PhysicsWorld.Gravity * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + _velocity * Time.Delta )
			.WithoutTags( "trigger", "npc", "player", "playercontroller" ).Run();
		WorldPosition = trace.EndPosition;
		if ( trace.Hit )
		{
			WorldPosition += trace.Normal * 0.5f;
			_velocity -= trace.Normal * System.MathF.Min( _velocity.Dot( trace.Normal ), 0 );
			_settled = trace.Normal.z > 0.7f;
		}
		PositionOffset = LocalPosition - _home;
	}

	void UpdateCarrierIcon()
	{
		if ( Carrier is not { IsValid: true } carrier || carrier.GetComponent<PlayerController>() is not { } player )
		{
			_icon?.Destroy();
			_icon = null;
			return;
		}
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( CarrierSprite ) ) return;
		if ( !_icon.IsValid() && Sandbox.Mounting.Directory.Get( "dod" ) is GameMount mount &&
			mount.GetIndexedSprite( CarrierSprite ) is { } sprite )
		{
			_icon = new GameObject( GameObject, false, "Objective carrier icon" ) { NetworkMode = NetworkMode.Never };
			var renderer = _icon.AddComponent<SpriteRenderer>();
			renderer.Sprite = sprite;
			var texture = sprite.Animations[0].Frames[0].Texture;
			renderer.Size = new Vector2( texture.Width, texture.Height );
			_icon.Enabled = true;
		}
		if ( _icon.IsValid() ) _icon.WorldPosition = player.EyePosition + Vector3.Up * 16;
	}

	void ClearCarrier()
	{
		if ( Carrier.IsValid() && Carrier.CarriedObjective == this ) Carrier.CarriedObjective = null;
		Carrier = null;
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost ) ClearCarrier();
	}

	static Vector3 CarryPosition( PlayerController player ) => player.WorldPosition + Vector3.Up * player.CurrentHeight * 0.5f;

	static void Play( SoundEvent sound, Vector3 position )
	{
		if ( sound.IsValid() ) Sound.Play( sound, position );
	}
}
