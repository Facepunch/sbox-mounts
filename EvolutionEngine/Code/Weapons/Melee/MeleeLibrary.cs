using System;

namespace EvolutionEngine;

/// <summary>What melee weapons share: their stances and animations, which are read once.</summary>
internal sealed class MeleeLibrary( WarframeMount mount )
{
	readonly Dictionary<string, MeleeStance> _stances = [];
	readonly Dictionary<string, MeleeClip> _clips = [];
	readonly Dictionary<Model, MeleeBody> _bodies = [];
	Transform[] _rest;

	/// <summary>Also reads the stance's animations, so that the first swing doesn't have to wait.</summary>
	public MeleeStance Stance( string weapon )
	{
		if ( _stances.TryGetValue( weapon, out var stance ) ) return stance;
		stance = new( mount.PackagesBin, mount.ModelHeaders, weapon );
		foreach ( var attack in stance.All )
		{
			Clip( attack.Clip );
			if ( attack.Windup is not null ) Clip( attack.Windup );
		}
		return _stances[weapon] = stance;
	}

	/// <summary>A clip that can't be read is null, and its attacks are skipped.</summary>
	public MeleeClip Clip( string path )
	{
		if ( path is null ) return null;
		if ( _clips.TryGetValue( path, out var clip ) ) return clip;
		try { clip = MeleeClip.Read( mount, path ); }
		catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException ) { Log.Warning( $"Skipping {path}: {e.Message}" ); }
		return _clips[path] = clip;
	}

	public MeleeBody Body( Model model )
	{
		if ( _bodies.TryGetValue( model, out var body ) ) return body;
		return _bodies[model] = new( model, _rest ??= MeleeClip.ReadRest( mount ) );
	}
}
