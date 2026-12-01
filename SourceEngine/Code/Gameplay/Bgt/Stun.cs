namespace Source1.Bgt;

[Hide]
public sealed class Stun : Component, PlayerController.IEvents
{
	const float PlayerDuration = 5;
	[Sync( SyncFlags.FromHost )] TimeUntil Recovery { get; set; }
	bool Stunned => Recovery > 0 && (Recovery <= PlayerDuration || !GetComponent<PlayerController>().IsValid());
	bool _playing;
	GameObject _stars;
	SoundHandle _sound;
	System.IDisposable _movement;
	StunAfterimage _afterimage;

	internal static void Apply( GameObject victim, float delay = 0 )
	{
		var stun = victim.GetComponent<Stun>();
		if ( stun.IsValid() && stun.Recovery > 0 ) return;
		float duration = PlayerDuration;
		if ( victim.GetComponent<Character>() is { } character )
		{
			if ( !character.Contestant || character.Health <= 0 ) return;
			var model = character.Renderer?.Model;
			if ( model.IsValid() && ModelSequences.Of( model ).FindActivity( "ACT_STUNNED" ) is { } clip
				&& model.AnimationClips().TryGetValue( clip, out var animation ) && animation.Duration > 0 )
				duration = animation.Duration;
			character.Restrain( asleep: true, duration: duration );
		}
		else if ( !victim.GetComponent<PlayerController>().IsValid() ) return;
		bool first = !stun.IsValid();
		if ( first ) stun = victim.AddComponent<Stun>();
		stun.Recovery = duration + delay;
		if ( first ) victim.Network.Refresh( stun );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Stunned == _playing ) return;
		Stop();
		if ( !Stunned ) return;
		_playing = true;
		var player = GetComponent<PlayerController>();
		bool localPlayer = player.IsValid() && !player.IsProxy;
		if ( Sounds.Sound( localPlayer ? "Player.Stunned" : "Player.DizzyBirds", "bgt" ) is { } sound )
			_sound = GameObject.PlaySound( sound );
		if ( !localPlayer )
		{
			var character = GetComponent<Character>();
			if ( !player.IsValid() && !character.IsValid() ) return;
			var renderer = player?.Renderer ?? character?.Renderer;
			var eyes = renderer?.GetAttachmentObject( "eyes" );
			_stars = eyes.IsValid() ? MountedEffects.Attach( "stun_stars", eyes, "bgt" )
				: MountedEffects.Attach( "stun_stars", GameObject, "bgt", new Transform( WorldTransform.PointToLocal( player?.EyePosition ?? character.EyePosition ) ) );
		}
		else
			_movement = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, SuppressMovement, nameof( Stun ), "Stunned player movement" );
	}

	void SuppressMovement()
	{
		if ( !Stunned ) return;
		Input.AnalogMove = Vector3.Zero;
		Input.Clear( "jump" );
	}

	protected override void OnPreRender()
	{
		if ( _movement is null || !_playing || Scene.Camera is not { } camera ) return;
		(_afterimage ??= new()).Draw( camera, ((float)Recovery / PlayerDuration).Clamp( 0, 1 ) );
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles angles )
	{
		if ( Stunned ) angles = default;
	}

	void Stop()
	{
		_playing = false;
		_movement?.Dispose();
		_movement = null;
		_afterimage?.Dispose();
		_afterimage = null;
		_sound?.Stop();
		_sound = null;
		if ( _stars.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _stars );
		_stars = null;
	}

	protected override void OnDisabled() => Stop();
}
