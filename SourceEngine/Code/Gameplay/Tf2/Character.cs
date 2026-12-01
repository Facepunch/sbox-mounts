using System;

namespace Source1.Tf2;

[Title( "TF2 Character" )]
[Category( "Team Fortress 2" )]
public sealed partial class Character : CreatureNpc
{
	[Property] public string Footstep { get; set; }
	[Property] public bool TimedFootsteps { get; set; }

	TimeUntil _nextStep;
	bool _left;

	bool? _hurtExpression;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || PlayerClass is null || !string.IsNullOrEmpty( VoicePrefix ) || Health <= 0 ) return;
		var hurt = Health < MaxHealth * 0.25f;
		if ( _hurtExpression == hurt || !Source1.Speech.Rules( "tf2" ).TryGetValue( "tlk_player_expression", out var rules ) ) return;
		_hurtExpression = hurt;
		var rule = rules.Where( r => r.Criteria.GetValueOrDefault( "playerclass" ) == PlayerClass.ToLowerInvariant()
			&& r.Criteria.All( c => c.Key == "playerclass" || (hurt && c.Key == "playerhealthfrac" && c.Value == "<0.25") ) )
			.OrderByDescending( r => r.Criteria.Count ).FirstOrDefault();
		GetComponent<ActorFace>()?.SetExpression( rule?.Responses.FirstOrDefault()?.Scene );
	}

	internal void PlayFootstep( bool left )
	{
		if ( !Animation.IsGrounded || Animation.MoveVelocity.WithZ( 0 ).Length <= GroundMoveThreshold ) return;

		var sound = Sounds.Sound( Footstep, "tf2" );
		if ( sound is null )
		{
			var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16, WorldPosition + Vector3.Down * 24 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( !hit.Hit || hit.Surface is null ) return;
			sound = left ? hit.Surface.SoundCollection.FootLeft : hit.Surface.SoundCollection.FootRight;
		}

		if ( sound is not null ) Sound.Play( sound, WorldPosition );
	}

	private protected override void PlayLocomotion( AnimationPlayer player, SourceModelSequenceData sequence, string clip, Vector3 velocity, float rate )
	{
		// Player sequences without contact markers use TF2's speed-based step interval.
		if ( !Application.IsDedicatedServer && TimedFootsteps && clip == Move
			&& Animation.IsGrounded && _nextStep <= 0 )
		{
			PlayFootstep( _left = !_left );
			_nextStep = MoveSpeed.Remap( 200, 450, 0.4f, 0.2f ) + (velocity.WithZ( 0 ).Length < MoveSpeed * 0.8f ? 0.1f : 0);
		}
		if ( sequence?.BlendAxes.Length == 2 )
		{
			var local = WorldRotation.Inverse * velocity.WithZ( 0 );
			var speed = local.Length;
			var fullStride = sequence.BlendGridSpeeds.DefaultIfEmpty().Max();
			if ( fullStride <= 1 ) fullStride = MoveSpeed;
			var stride = Math.Min( speed / fullStride, 1 );
			// Mercenaries use a square direction grid. Robots use yaw and stride length.
			var edge = Math.Max( Math.Abs( local.x ), Math.Abs( local.y ) );
			var scale = edge > 0 ? stride / edge : 0;
			player.SetPoseParameter( "move_x", local.x * scale );
			player.SetPoseParameter( "move_y", -local.y * scale );
			player.SetPoseParameter( "move_scale", stride );
			rate = Math.Max( 1, speed / fullStride );
		}
		player.Play( clip, rate, blend: true );
	}
}
