using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>
/// What the animations of an enemy sound like. They only have names of events, and the controller that plays them in the game has a
/// sound or an effect for some of those. The others are for characters with the same animations.
/// </summary>
internal sealed class NpcMoves
{
	/// <param name="Bone">What touches the ground, or null for the enemy itself.</param>
	/// <param name="Effect">Has an effect for each material.</param>
	/// <param name="Reach">From how far it can be heard, in inches.</param>
	public sealed record Contact( string Bone, string Effect, SurfaceSounds Sounds, float Reach );

	/// <summary>Everything that happens at one moment of an animation.</summary>
	/// <param name="Time">As a fraction.</param>
	/// <param name="Step">Null when it is not a step.</param>
	/// <param name="Sounds">With how often each plays, from 0 to 1.</param>
	/// <param name="Reach">From how far those can be heard, in inches.</param>
	public sealed record Cue( float Time, Contact Step, (WarframeSound Sound, float Chance)[] Sounds, float Reach );

	/// <param name="Fall">For the end of an enemy that has no event for when it hits the ground. Null for all others.</param>
	/// <param name="LimpTime">When the game lets go of the body, as a fraction.</param>
	public sealed record Clip( bool Loops, Cue[] Cues, Contact Fall, float LimpTime );

	static readonly Dictionary<(string Avatar, string Id), NpcMoves> Cache = [];
	static WarframeMount _mount;

	readonly Dictionary<string, Clip> _clips = [];

	/// <summary>Returns null for an enemy that the game knows nothing about.</summary>
	public static NpcMoves For( WarframeMount mount, string avatar, NpcDefinition definition )
	{
		if ( _mount != mount )
		{
			_mount = mount;
			Cache.Clear();
		}
		if ( Cache.TryGetValue( (avatar, definition.Id), out var moves ) ) return moves;
		try { moves = new( mount, avatar, definition ); }
		catch ( InvalidDataException e ) { Log.Warning( $"No steps for {avatar}: {e.Message}" ); }
		return Cache[(avatar, definition.Id)] = moves;
	}

	NpcMoves( WarframeMount mount, string avatar, NpcDefinition definition )
	{
		var (packages, library) = (mount.PackagesBin, mount.Sounds);
		var controller = library.Value( avatar, "AnimControllerType" );
		var (soundFolder, sounds) = List( packages, controller, "SoundEvents" );
		var (stepFolder, steps) = List( packages, controller, "SurfaceSensitiveEffects" );
		var contacts = new Dictionary<(string Bone, string Effect), Contact>();
		var fall = ReadFall();

		foreach ( var (name, path, loops) in definition.Clips() )
		{
			var events = TimedEvent.Read( packages, mount.ModelHeaders, path, _ => true );
			var cues = events.Select( x => ReadCue( x, name == "run" ) ).Where( x => x.Step is not null || x.Sounds.Length > 0 ).ToArray();
			bool falls = name.StartsWith( "death", StringComparison.Ordinal ) && !cues.Any( x => x.Sounds.Length > 0 );
			_clips[name] = new( loops, cues, falls ? fall : null, events.FirstOrDefault( x => x.Name is "StartRagdoll" or "FadeToRagdoll" ).Time );
		}

		Cue ReadCue( TimedEvent timed, bool runs )
		{
			var heard = sounds.Where( x => x["EventName"]?.Value == timed.Name && PropertyNode.IsSet( x["Sound"]?.Value ) )
				.Select( x => (Sound: library.Find( PackagesBin.ResolvePath( soundFolder, x["Sound"].Value ) ), Chance: x["Chance"]?.Number ?? 1) ).Where( x => x.Sound is not null ).ToArray();
			return new( timed.Time, ReadStep( timed.Name, runs ), heard, heard.Select( x => x.Sound.Event.Distance ).DefaultIfEmpty().Max() );
		}

		Contact ReadStep( string name, bool runs )
		{
			if ( steps.FirstOrDefault( x => x["AnimEventSymbols"]?.Children.Any( y => y.Value == name ) == true ) is not { } step ) return null;
			var effect = runs ? step["OverridePostures"]?.Children.FirstOrDefault( x => x["Posture"]?.Value == "RUN" )?["OverrideHitEffect"]?.Value : null;
			if ( !PropertyNode.IsSet( effect ) ) effect = step["HitEffect"]?.Value;
			return PropertyNode.IsSet( effect ) ? ContactOf( step["RaycasterBoneName"]?.Value, PackagesBin.ResolvePath( stepFolder, effect ) ) : null;
		}

		// The effect for when a limp body touches something.
		Contact ReadFall()
		{
			var body = library.Value( library.Value( avatar, "DamageControllerType" ), "RagdollScene" );
			var (folder, touches) = List( packages, body, "ContactEffects" );
			return touches.Select( x => x["HitEffect"]?.Value ).FirstOrDefault( PropertyNode.IsSet ) is { } effect ? ContactOf( null, PackagesBin.ResolvePath( folder, effect ) ) : null;
		}

		Contact ContactOf( string bone, string effect )
		{
			if ( !PropertyNode.IsSet( bone ) ) bone = null;
			if ( contacts.TryGetValue( (bone, effect), out var contact ) ) return contact;
			var surfaces = new SurfaceSounds( packages, library, effect );
			return contacts[(bone, effect)] = new( bone, effect, surfaces, surfaces.For( null ).Select( x => x.Event.Distance ).DefaultIfEmpty().Max() );
		}
	}

	/// <summary>Returns null for an animation that is not one of its own.</summary>
	public Clip ClipOf( string name ) => name is null ? null : _clips.GetValueOrDefault( name );

	/// <summary>The nearest list replaces those that it inherits, even if it is empty.</summary>
	static (string Folder, List<PropertyNode> Items) List( PackagesBin packages, string path, string key )
	{
		if ( path is not null && packages.Contains( path ) )
			foreach ( var entry in packages.Lineage( path ) )
				if ( PropertyNode.Parse( packages.ReadText( entry ) )[key] is { } list ) return (PackagesBin.FolderOf( entry ), list.Children);
		return (null, []);
	}
}
