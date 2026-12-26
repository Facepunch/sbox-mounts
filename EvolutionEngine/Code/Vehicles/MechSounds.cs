using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The sounds and steps of a Necramech. Its animations say when it makes most of them.</summary>
internal sealed class MechSounds
{
	const string Folder = "/Lotus/Sounds/Vehicles/NechroMech/";
	const string LeftStep = "StepL", RightStep = "StepR", Land = "SFXNechroMechFallLand";
	const float WindTime = 0.7f;
	/// <summary>The growls are more than twice as loud as the gun, and would drown it.</summary>
	const float VoiceBehindGun = 0.2f;
	const float GunTime = 0.8f;

	readonly SoundSource _source;
	readonly Dictionary<string, WarframeSound[]> _events;
	readonly Dictionary<string, TimedEvent[]> _clips = [];
	readonly Dictionary<string, Foot> _feet = [];
	readonly SequencePlayer _hover, _slide, _walk;

	string _motion = "idle";
	float _time;
	TimeSince _fell, _moved = 100, _shot = 100;
	bool _hasWind;

	/// <param name="Bone">What the foot is below, or null.</param>
	/// <param name="Walk">The hit effect for walking, and <paramref name="Run"/> for sprinting.</param>
	sealed record Foot( string Bone, (string Effect, SurfaceSounds Sounds) Walk, (string Effect, SurfaceSounds Sounds) Run );

	/// <param name="controller">The entry in Packages.bin of what plays its animations.</param>
	/// <param name="walk">The sequence for when it moves.</param>
	public MechSounds( WarframeMount mount, SoundSource source, string controller, string walk )
	{
		_source = source;
		var (packages, library) = (mount.PackagesBin, mount.Sounds);
		var properties = packages.Contains( controller ) ? PropertyNode.Parse( packages.ReadText( controller ) ) : null;
		_events = (properties?["SoundEvents"]?.Children ?? []).Where( x => PropertyNode.IsSet( x["EventName"]?.Value ) && PropertyNode.IsSet( x["Sound"]?.Value ) )
			.GroupBy( x => x["EventName"].Value, x => library.Find( x["Sound"].Value ) ).ToDictionary( x => x.Key, x => x.Where( y => y is not null ).ToArray() );
		foreach ( var effect in properties?["SurfaceSensitiveEffects"]?.Children ?? [] )
		{
			if ( !PropertyNode.IsSet( effect["HitEffect"]?.Value ) ) continue;
			var run = effect["OverridePostures"]?.Children.FirstOrDefault( x => x["Posture"]?.Value == "RUN" )?["OverrideHitEffect"]?.Value;
			var bone = effect["RaycasterBoneName"]?.Value;
			var step = Step( effect["HitEffect"].Value );
			var foot = new Foot( PropertyNode.IsSet( bone ) ? bone : null, step, PropertyNode.IsSet( run ) ? Step( run ) : step );
			foreach ( var name in effect["AnimEventSymbols"]?.Children ?? [] ) _feet.TryAdd( name.Value, foot );
		}
		foreach ( var (name, path, _) in WarframeVehicles.ClipsOf( controller ) ) _clips[name] = TimedEvent.Read( packages, mount.ModelHeaders, path, _ => true );
		_hover = new( library, source, library.Sequence( Folder + "NechroMechHoverSeq" ) );
		_slide = new( library, source, library.Sequence( Folder + "NechroMechSlideSeq" ) );
		_walk = new( library, source, library.Sequence( walk ) );

		(string, SurfaceSounds) Step( string path ) => (path, new SurfaceSounds( packages, library, path ));
	}

	static bool IsInAir( string motion ) => motion is "jump" or "fall" or "boost";

	/// <param name="time">How far the animation is, as a fraction.</param>
	/// <param name="findStep">Finds the ground below a bone.</param>
	/// <param name="showStep">Gets the hit effect of each step.</param>
	public void Update( string motion, float time, bool own, float speed, Func<string, SceneTraceResult> findStep, Action<string, SceneTraceResult> showStep )
	{
		if ( motion != _motion ) Change( motion, own );
		// A jump or a short stop is not the end of a walk.
		if ( motion is "walk" or "run" or "sprint" or "back" or "left" or "right" or "slide" || IsInAir( motion ) && _moved < 0.4f ) _moved = 0;
		_hover.Update( motion == "boost", own, speed );
		_slide.Update( motion == "slide", own, speed );
		_walk.VoiceLevel = _shot < GunTime ? VoiceBehindGun : 1;
		_walk.Update( _moved < 0.4f, own, speed );
		if ( motion == "fall" && !_hasWind && _fell > WindTime )
		{
			_hasWind = true;
			Play( "SFXNechroMechFall", own );
		}

		// Loops start over.
		bool wrapped = time < _time;
		foreach ( var (at, name, _) in _clips.GetValueOrDefault( motion, [] ) )
		{
			if ( wrapped ? at < _time && at >= time : at < _time || at >= time ) continue;
			if ( _feet.TryGetValue( name, out var foot ) && !IsInAir( motion ) )
			{
				var (effect, sounds) = motion == "sprint" ? foot.Run : foot.Walk;
				var ground = findStep( foot.Bone );
				foreach ( var sound in sounds.For( SurfaceSounds.MaterialOf( ground.Surface ) ) ) _source.Play( sound.For( own ), own );
				showStep( effect, ground );
			}
			// The landing has already been heard.
			if ( name != Land && !(IsInAir( motion ) && name is LeftStep or RightStep) ) Play( name, own );
		}
		_time = time;
	}

	void Change( string motion, bool own )
	{
		bool wasInAir = IsInAir( _motion ), isInAir = IsInAir( motion );
		if ( isInAir && !wasInAir ) (_fell, _hasWind) = (0, false);
		if ( motion == "jump" ) Play( "SFXNechroMechJump", own );
		// Not after every bump.
		if ( wasInAir && !isInAir && _fell > 0.25f ) Play( Land, own );
		if ( motion == "sprint" ) Play( "SFXNechroMechSprintStart", own );
		if ( _motion == "sprint" && !isInAir ) Play( "SFXNechroMechSprintStop", own );
		(_motion, _time) = (motion, 0);
	}

	/// <summary>Makes room for the sound of a shot.</summary>
	public void OnShot() => _shot = 0;

	public void Play( string name, bool own )
	{
		foreach ( var sound in _events.GetValueOrDefault( name, [] ) ) _source.Play( sound.For( own ), own );
	}

	public void Stop()
	{
		foreach ( var player in new[] { _hover, _slide, _walk } ) player.Cut();
	}
}
