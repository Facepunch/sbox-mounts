using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class ChainsawExecution : Component, ICameraModifier
{
	const string ModelPath = "mount://cof/cryoffear/models/chainsawguy2.mdl.vmdl";
	const string HitSound = "boss/sawer/chainsawed_player.wav";

	[Property] public PlayerController Victim { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince Age { get; set; }

	StudioSequence _clip;
	SkinnedModelRenderer _renderer;
	int _nextEvent;
	TimeUntil _nextBlood;
	bool _bleeding, _finished, _controlsCaptured, _renderCaptured;
	bool _input, _look, _bodyEnabled;

	internal static bool TryStart( ChainsawBoss boss, PlayerController victim )
	{
		if ( !Networking.IsHost || !victim.IsValid() || MapState.PlayerVitals( victim ) is not { Health: > 0 } ||
			boss.Scene.GetAllComponents<ChainsawExecution>().Any( x => x.Victim == victim ) ) return false;

		var model = Model.Load( ModelPath );
		if ( !model.IsValid() || model.IsError ) return false;

		var origin = (boss.WorldPosition + victim.WorldPosition) * 0.5f + Vector3.Up;
		var rotation = Rotation.FromYaw( boss.WorldRotation.Angles().yaw + 180 );
		var player = new GameObject( false, "Sawer execution" )
		{
			NetworkMode = NetworkMode.Object,
			WorldTransform = new Transform( origin, rotation )
		};
		var renderer = player.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = true;
		renderer.CreateAttachments = true;
		var execution = player.AddComponent<ChainsawExecution>();
		execution.Victim = victim;
		execution.Age = 0;
		player.Enabled = true;
		if ( Networking.IsActive ) player.NetworkSpawn();
		return true;
	}

	protected override void OnStart()
	{
		if ( Sandbox.Mounting.Directory.Get( "cof" )?.GetByPath( ModelPath ) is not ModelLoader loader ) return;
		loader.EnsureNpcAnimations();
		_clip = loader.Sequences.FirstOrDefault( x => x.Name == "action" );
		_renderer = GetComponent<SkinnedModelRenderer>();
		if ( _clip is not null && _renderer.IsValid() )
			_renderer.Animation.Graph = loader.AnimationGraphs.GetGraph( [_clip] );
	}

	protected override void OnUpdate()
	{
		if ( !Victim.IsValid() || _clip is null )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}

		HoldVictim();
		var time = System.MathF.Min( Age, _clip.Duration );
		if ( _renderer.IsValid() && _renderer.Animation.IsValid )
		{
			_renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, _clip.Name );
			_renderer.Animation.Parameters.Set( _clip.TimeParameter, time / _clip.Duration );
		}
		while ( _nextEvent < _clip.Events.Length && _clip.Events[_nextEvent].Frame <= time * _clip.Description.Fps )
			HandleEvent( _clip.Events[_nextEvent++].Index );

		if ( !Networking.IsHost ) return;
		if ( _bleeding && !_finished && _nextBlood <= 0 )
		{
			_nextBlood = 0.1f;
			Spurt( "attachment2" );
			Spurt( "attachment3" );
		}
		if ( time >= _clip.Duration ) GameObject.Destroy();
	}

	void HoldVictim()
	{
		if ( !_renderCaptured && Victim.Renderer.IsValid() )
		{
			_bodyEnabled = Victim.Renderer.Enabled;
			Victim.Renderer.Enabled = false;
			_renderCaptured = true;
		}
		if ( Victim.IsProxy || _controlsCaptured ) return;
		_input = Victim.UseInputControls;
		_look = Victim.UseLookControls;
		Victim.UseInputControls = Victim.UseLookControls = false;
		Victim.WishVelocity = Vector3.Zero;
		if ( Victim.Body.IsValid() ) Victim.Body.Velocity = Vector3.Zero;
		_controlsCaptured = true;
	}

	void HandleEvent( int id )
	{
		if ( id == 2 && Networking.IsHost && Sandbox.Mounting.Directory.Get( "cof" ) is GameMount mount )
			mount.NpcAudio.Emit( HitSound, Victim.WorldPosition, attenuation: 0.8f );
		if ( id == 3 )
		{
			_bleeding = true;
			if ( _renderer?.Model?.Parts.All.FirstOrDefault( part => part.Choices.Count > 1 ) is { } gore )
				_renderer.SetBodyGroup( gore.Name, 1 );
		}
		if ( id != 1 || !Networking.IsHost || _finished ) return;

		_finished = true;
		if ( MapState.PlayerVitals( Victim ) is not { Health: > 0 } vitals ) return;
		var damage = new DamageInfo( float.MaxValue, GameObject, GameObject ) { Position = Victim.EyePosition };
		damage.Tags.Add( "slash" );
		damage.Tags.Add( "nevergib" );
		vitals.OnDamage( damage );
	}

	void Spurt( string attachment )
	{
		if ( _renderer?.GetAttachment( attachment ) is { } point )
			BloodEffects.Spray( Npc.BloodColor.Red, point.Position, 80, "cof" );
	}

	protected override void OnDisabled()
	{
		if ( !Victim.IsValid() ) return;
		if ( _renderCaptured && Victim.Renderer.IsValid() ) Victim.Renderer.Enabled = _bodyEnabled;
		if ( !_controlsCaptured ) return;
		Victim.UseInputControls = _input;
		Victim.UseLookControls = _look;
	}

	int ICameraModifier.CameraOrder => 350;
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !Victim.IsValid() || Victim.IsProxy || camera != Scene.Camera || Age < 8f / 30f ) return;
		view.FieldOfView = 70;
	}
}
