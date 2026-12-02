using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 creature's special melee: the prowler's leap (ACT_MELEE_CHARGE, then ACT_MELEE_CHARGE_HIT or _MISS) and
/// the reaper's ground slam. Within its range of its target, facing it (MeleeChargeCosAngleRange) with a clear line, it
/// plays the move, travelling along the clip's authored ground motion as the game moves the NPC (stopping at walls). At the
/// clip's hit event it damages every enemy within the radius, in front of it or, for the slam, all round, and knocks
/// players back (DF_KNOCK_BACK).
/// </summary>
[Title( "Titanfall 2 Strike" )]
[Category( "Titanfall 2" )]
public sealed class Strike : CreatureBehaviour
{
	static readonly string[] HitEvents = ["AE_MELEE_HIT", "AE_NPC_CHARGE_HIT", "AE_RADIUS_DAMAGE_DEF", "AE_NPC_RADIUS_HIT"];

	[Property] public string Activity { get; set; } = "ACT_MELEE_CHARGE";
	[Property] public string HitActivity { get; set; }
	[Property] public string MissActivity { get; set; }
	[Property] public float MinRange { get; set; }
	[Property] public float MaxRange { get; set; } = 240;
	/// <summary>Seconds from the end of one strike to the next.</summary>
	[Property] public float Interval { get; set; } = 3;
	[Property] public float Damage { get; set; } = 25;
	[Property] public float Radius { get; set; } = 60;
	[Property] public bool AllRound { get; set; }
	[Property] public bool Travels { get; set; } = true;
	[Property] public float Knockback { get; set; } = 400;

	[Sync( SyncFlags.FromHost )] string Playing { get; set; }
	public override string Animation => Playing;
	public override bool AllowsRun => true;

	string _clip, _hit, _miss;
	float _hitTime;
	bool _struck;
	TimeSince _started;
	TimeSince _last = 10;
	Transform _anchor;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_clip = sequences.FindActivity( Activity );
		_hit = HitActivity is null ? null : sequences.FindActivity( HitActivity );
		_miss = MissActivity is null ? null : sequences.FindActivity( MissActivity );
		var cue = sequences.Get( _clip )?.Events.FirstOrDefault( e => HitEvents.Contains( e.Name ) );
		_hitTime = (cue?.Cycle ?? 0.5f) * Duration( _clip, 1 );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices =>
		new[] { _clip, _hit, _miss }.Where( x => x is not null ).Select( x => (x, false) );

	public override bool Think( GameObject target )
	{
		var npc = Npc;
		if ( !npc.IsValid() || _clip is null )
			return false;
		if ( Playing is not null )
			return Continue();
		if ( !target.IsValid() || _last < Interval || npc.IsAirborne )
			return false;

		var to = (target.WorldPosition - WorldPosition).WithZ( 0 );
		var distance = to.Length;
		if ( distance < MinRange || distance > MaxRange || !AllRound && to.Normal.Dot( WorldRotation.Forward.WithZ( 0 ).Normal ) < 0.5f )
			return false;
		var eye = WorldPosition + Vector3.Up * npc.EyeHeight;
		if ( Scene.Trace.Ray( eye, target.GetBounds().Center ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger", "ragdoll" ).Run().Hit )
			return false;

		npc.Movement?.Stop();
		WorldRotation = Rotation.LookAt( to );
		Begin( _clip );
		_struck = false;
		return true;
	}

	void Begin( string clip )
	{
		Playing = clip;
		_started = 0;
		_anchor = WorldTransform;
	}

	bool Continue()
	{
		if ( Travels )
			Travel();
		if ( Playing == _clip && !_struck && _started >= _hitTime )
		{
			_struck = true;
			var landed = Hit();
			if ( (landed ? _hit : _miss) is { } next )
			{
				Begin( next );
				return true;
			}
		}
		if ( _started < Duration( Playing, 1 ) )
			return true;
		Playing = null;
		_last = 0;
		return false;
	}

	/// <summary>Every enemy within the radius (in front unless all round) takes the strike; true if any did.</summary>
	bool Hit()
	{
		var npc = Npc;
		var center = WorldPosition + (AllRound ? Vector3.Zero : WorldRotation.Forward * Radius * 0.5f) + Vector3.Up * 40;
		var landed = false;
		foreach ( var victim in Scene.FindInPhysics( new Sphere( center, Radius ) ).Select( x => x.Root ).Distinct() )
		{
			if ( victim == GameObject.Root || victim.GetComponentInChildren<Component.IDamageable>() is null
				|| npc.GetDisposition( victim ) != Disposition.Hostile )
				continue;
			npc.Damage( victim, WorldPosition, victim.GetBounds().Center, "melee", Damage );
			if ( Npcs.IsPlayer( victim ) && Knockback > 0 )
				CreatureNpc.KnockbackPlayer( victim, ((victim.WorldPosition - WorldPosition).WithZ( 0 ).Normal + Vector3.Up * 0.5f) * Knockback );
			landed = true;
		}
		return landed;
	}

	/// <summary>Follows the playing clip's ground motion from where it began, stopping short of walls.</summary>
	void Travel()
	{
		if ( ModelSequences.Of( ConfiguredModel ).Get( Playing ) is not { } sequence || Duration( Playing, 0 ) <= 0 )
			return;
		var cycle = Math.Clamp( _started / Duration( Playing, 1 ), 0, 1 );
		var position = sequence.Movement * cycle;
		if ( sequence.MovementPath is { Length: > 1 } path )
		{
			var at = cycle * (path.Length - 1);
			var index = Math.Min( (int)at, path.Length - 2 );
			position = Vector3.Lerp( path[index], path[index + 1], at - index );
		}
		var target = _anchor.PointToWorld( position.WithZ( 0 ) ).WithZ( WorldPosition.z );
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 24, target + Vector3.Up * 24 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "trigger", "ragdoll" ).Run();
		if ( !tr.Hit )
			WorldPosition = target;
	}
}
