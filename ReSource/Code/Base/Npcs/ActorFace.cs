using System;
using Sandbox.Npcs;

namespace Respawn;

/// <summary>Actors share blink timing over the network and evaluate facial controls alongside local voice playback.</summary>
public sealed class ActorFace : Component
{
	[Sync] TimeSince LastBlink { get; set; }
	[Sync] string Expression { get; set; }
	[Sync] TimeSince ExpressionAge { get; set; }
	[Sync] string Dialogue { get; set; }
	[Sync] TimeSince DialogueAge { get; set; }
	RespawnGameMount _mount;
	TimeUntil _nextBlink;

	BaseNpc _npc;
	ModelFace _face;
	SkinnedModelRenderer _renderer;
	Model _model;
	ModelFlexRules _rules;
	bool _canBlink;
	[Property] public bool RepeatExpression { get; set; }
	[Property] public string PhonemeFile { get; set; } = "phonemes";
	internal float MaxBlinkInterval { get; set; } = 4.5f;
	internal Vector3? EyeTarget { get; set; }

	internal void SetExpression( string path )
	{
		if ( Expression == path ) return;
		Expression = path;
		ExpressionAge = 0;
	}

	// A peer entering visibility mid-scene can sample the current pose from its start time.
	internal void SetDialogue( string path )
	{
		if ( path is null && Dialogue is null ) return;
		Dialogue = path;
		if ( path is not null ) DialogueAge = 0;
	}

	protected override void OnStart() => _npc = GetComponent<BaseNpc>();

	protected override void OnUpdate()
	{
		if ( !_npc.IsValid() || _npc.Health <= 0 || _npc.Renderer is not { } renderer || !renderer.IsValid() ) return;
		if ( renderer != _renderer || renderer.Model != _model )
		{
			_face?.Clear();
			_face = null;
			_renderer = renderer;
			_model = renderer.Model;
			_rules = _model?.GetData<ModelFlexRules>();
			_canBlink = _rules?.Controllers.Any( c => c.Name == "blink" ) == true;
		}
		if ( _rules is null ) return;
		if ( Networking.IsHost && _canBlink && _nextBlink <= 0 )
		{
			LastBlink = 0;
			_nextBlink = Game.Random.Float( 1.5f, MaxBlinkInterval );
		}
		if ( Application.IsDedicatedServer ) return;
		if ( _face is null )
		{
			if ( Sandbox.Mounting.Directory.Get( MountContent.Of( _model ) ) is not RespawnGameMount mount ) return;
			_mount = mount;
			_face = new( renderer, _rules, mount, PhonemeFile );
		}
		float age = LastBlink;
		float blink = 0;
		if ( _canBlink && age >= 0 && age < 0.2f )
		{
			var t = 2 * MathF.Sqrt( MathF.Max( 0, MathF.Sin( age * MathF.PI / 0.4f ) ) );
			blink = MathF.Min( t, 2 - t );
		}
		var speech = GetComponent<SentencePlayer>();
		var dialogue = speech?.ResponseScene ?? _mount.FacialScene( Dialogue );
		float ageOfLine = speech?.ResponseScene is null ? DialogueAge : speech.ResponseAge;
		if ( dialogue is not null && ageOfLine >= dialogue.Duration ) dialogue = null;
		var expression = _mount.FacialScene( Expression );
		float expressionTime = ExpressionAge;
		if ( RepeatExpression && expression is { Duration: > 0, LoopEnd: 0 } ) expressionTime %= expression.Duration;
		var voice = speech?.VoiceHandle;
		var visemes = speech?.ResponseScene is not null && speech.Sentence is null && voice.IsValid() && _face.HasVisemePoses && dialogue?.IgnorePhonemes != true
			? voice.LipSync : null;
		if ( visemes is not null ) visemes.Enabled = true;
		_face.Update( speech?.Sentence, speech?.VoiceHandle?.Time ?? 0, blink, expression, expressionTime,
			EyeTarget ?? (_npc.Animation is { IsLooking: true } animation ? animation.CalculateLookPosition() : null), dialogue, ageOfLine, visemes?.Visemes );
	}

	protected override void OnDisabled() => _face?.Clear();
}
