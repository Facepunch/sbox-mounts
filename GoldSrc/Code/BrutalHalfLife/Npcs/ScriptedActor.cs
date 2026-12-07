using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class ScriptedActor : Component, IScriptedSequenceHandler
{
	readonly StudioSequenceEvents _events = new();
	ScriptedSequence _script;
	GameObject _activator;
	SkinnedModelRenderer _renderer;
	NpcAudio _audio;
	Npc _corpse;
	StudioSequence _clip;
	TimeSince _elapsed;
	float _duration;
	float? _deathAt;
	internal bool PlayingDeath => _corpse.IsValid();

	bool IScriptedSequenceHandler.TryPlay( ScriptedSequence script, GameObject activator )
	{
		var actor = GetComponent<Monster>();
		var renderer = actor?.Renderer;
		if ( !renderer.IsValid() || renderer.Model?.ResourcePath is not { } path ||
			Sandbox.Mounting.Directory.Get( "bhl" ) is not GameMount mount ||
			mount.GetByPath( path ) is not ModelLoader loader ) return false;
		var clip = loader.Sequences.FirstOrDefault( clip =>
			string.Equals( clip.Description.Label, script.PlaySequence, System.StringComparison.OrdinalIgnoreCase ) );
		if ( clip is null ) return false;
		var death = clip.Events.FirstOrDefault( e => e.Index == 1000 );
		var npc = actor.Npc;
		if ( npc.IsValid() && (!script.LeaveCorpse || death.Index != 1000) ) return false;

		_renderer = renderer;
		_clip = clip;
		if ( npc.IsValid() )
		{
			// These actors die during the cinematic. Leave the model in its authored pose when it ends.
			_corpse = npc;
			_deathAt = death.Frame / clip.Description.Fps;
			npc.Movement?.Stop();
			npc.Enabled = false;
			if ( npc.Movement.IsValid() ) npc.Movement.Enabled = false;
			if ( GetComponent<NavMeshAgent>() is { } agent ) agent.Enabled = false;
			if ( GetComponent<Rigidbody>() is { } body ) body.Enabled = false;
			_renderer.UseAnimGraph = true;
			_renderer.Animation.Graph = loader.AnimationGraphs.GetGraph( clip );
			_renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, clip.Name );
			_renderer.Animation.Parameters.Set( clip.TimeParameter, 0f );
		}
		else
		{
			_renderer.Sequence.Name = clip.Name;
			_renderer.Sequence.Looping = false;
			_renderer.Sequence.Time = 0;
		}
		if ( script.MoveTo == 4 )
		{
			WorldPosition = script.WorldPosition;
			WorldRotation = script.WorldRotation;
			Transform.ClearInterpolation();
		}
		_audio = mount.NpcAudio;
		_events.Reset( clip, 0, includeFirstFrame: true );
		_script = script;
		_activator = activator;
		_elapsed = 0;
		_duration = clip.Duration;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( !_script.IsValid() || !_renderer.IsValid() ) return;
		var time = System.MathF.Min( _elapsed, _duration );
		if ( _corpse.IsValid() ) _renderer.Animation.Parameters.Set( _clip.TimeParameter, time / _duration );
		_events.Update( _audio, _renderer, time, false, _corpse, grounded: true );
		if ( _deathAt is { } deathAt && _elapsed >= deathAt )
		{
			_deathAt = null;
			// Assigning Health would run the ordinary death handler and destroy the actor mid-clip.
			GameObject.Tags.Remove( "npc" );
		}
		if ( _elapsed < _duration ) return;
		var script = _script;
		_script = null;
		if ( _corpse.IsValid() )
		{
			foreach ( var collider in GameObject.GetComponentsInChildren<Collider>() ) collider.Enabled = false;
			if ( _renderer.GetComponent<ModelHitboxes>() is { } hitboxes ) hitboxes.Enabled = false;
		}
		if ( Networking.IsHost ) script.Finish( _activator );
	}
}
