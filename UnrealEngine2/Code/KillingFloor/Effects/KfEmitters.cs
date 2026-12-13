using Sandbox;
using System;
using System.Collections.Generic;
using UnrealEngine2.Formats;

namespace UnrealEngine2.KillingFloor.Effects;

/// <summary>
/// Reads Killing Floor's particle effects (<c>Emitter</c> subclasses such as <c>KFMonsterFlame</c> or
/// <c>FlameThrowerFlameB</c>) from the compiled script packages in the player's install (<c>System/*.u</c>), using the
/// shared UE2 emitter reader. Same approach as Postal 2's <c>WeaponCatalog.ReadEmitters</c>:
/// <list type="number">
/// <item>index every class in the packages by <c>Package/Class</c>, with its parent;</item>
/// <item>read the class defaults' <c>Emitters</c> array (walking up to the parent class when a subclass doesn't
/// redefine it);</item>
/// <item>read each emitter sub-object over the defaults of its own emitter class (<c>Engine.SpriteEmitter</c>...).</item>
/// </list>
/// Only <c>Emitter</c> effects are supported; the older <c>xEmitter</c> ones (KF's flamethrower muzzle flame) are not.
/// </summary>
internal sealed class KfEmitters
{
	/// <summary>
	/// A UE2 actor light. <c>Hue</c> and <c>Saturation</c> are bytes (saturation 0 is full colour, 255 white),
	/// <c>Brightness</c> is 0-255ish and <c>Radius</c> is in UE2's light-radius units (25 Unreal units each).
	/// <c>Type</c> 1 is steady, 2 (LT_Flicker) and above vary.
	/// </summary>
	public sealed record EffectLight( byte Type, byte Hue, byte Saturation, float Brightness, float Radius )
	{
		public Color Color => new ColorHsv( Hue / 255f * 360f, 1 - Saturation / 255f, 1 ).ToColor();
		/// <summary>UE2's light reach, in Unreal units: 25 per unit of LightRadius, plus one.</summary>
		public float ReachUnits => 25 * (Radius + 1);
		public bool Flickers => Type >= 2;
	}

	readonly record struct Entry( string Parent, string File, UnrealPackage Package, int Export, string PackageName );

	readonly BaseFileSystem files;
	readonly Dictionary<string, Entry> classes = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UnrealParticleEmitter> emitterDefaults = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Indexes the named packages, for example <c>Engine</c> and <c>KFMod</c>, from <c>System/</c>.</summary>
	public KfEmitters( BaseFileSystem files, params string[] packages )
	{
		this.files = files;
		foreach ( var name in packages )
		{
			var path = $"System/{name}.u";
			if ( !files.FileExists( path ) ) continue;
			using var stream = files.OpenRead( path );
			var package = new UnrealPackage( stream );
			for ( int i = 0; i < package.Exports.Length; i++ )
			{
				var export = package.Exports[i];
				if ( export.Class == 0 && export.Super != 0 )
					classes.TryAdd( $"{name}/{package.ObjectPath( export.Object )}", new( package.ObjectPath( export.Super, name ), path, package, i, name ) );
			}
		}
	}

	/// <summary>
	/// The emitters of an effect class (<c>KFMod.KFMonsterFlame</c> or <c>KFMod/KFMonsterFlame</c>), or null when the
	/// class is unknown, isn't an <c>Emitter</c>, or has no sprite emitters.
	/// </summary>
	public UnrealParticleEmitter[] Read( string effectClass )
	{
		var key = effectClass.Replace( '.', '/' );
		if ( !DerivesFrom( key, "Engine/Emitter" ) ) return null;
		try
		{
			for ( var current = key; current is not null && classes.TryGetValue( current, out var entry ); current = entry.Parent )
				if ( ReadEmitters( entry ) is { Length: > 0 } layers ) return layers;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Killing Floor: couldn't read effect {effectClass}: {e.Message}" );
		}
		return null;
	}

	UnrealParticleEmitter[] ReadEmitters( Entry entry )
	{
		using var stream = files.OpenRead( entry.File );
		using var reader = new ExportReader( stream, entry.Package, entry.Package.Exports[entry.Export] );
		reader.SeekClassDefaults();
		while ( reader.ReadTag( out var tag ) )
		{
			if ( tag.Name == "Emitters" )
			{
				var layers = new List<UnrealParticleEmitter>();
				foreach ( int id in reader.ReadArray( tag, reader.ReadIndex ) )
				{
					if ( id <= 0 ) continue;
					var export = entry.Package.Exports[id - 1];
					var classPath = entry.Package.ObjectPath( export.Class, entry.PackageName );
					// Sprite emitters only: KF's fire, smoke and sparks. Beam and mesh emitters need more than a sheet.
					if ( !classPath.Equals( "Engine/SpriteEmitter", StringComparison.OrdinalIgnoreCase ) && !DerivesFrom( classPath, "Engine/SpriteEmitter" ) ) continue;
					using var sprite = new ExportReader( stream, entry.Package, export );
					var layer = UnrealParticleEmitter.Read( sprite, entry.Package, entry.PackageName, DefaultsFor( classPath ) );
					if ( !string.IsNullOrEmpty( layer.Texture ) ) layers.Add( layer );
				}
				return layers.ToArray();
			}
			stream.Position = tag.End;
		}
		return null;
	}

	// An emitter class's own defaults, over its parent's (Engine.SpriteEmitter over Engine.ParticleEmitter).
	UnrealParticleEmitter DefaultsFor( string classPath )
	{
		if ( emitterDefaults.TryGetValue( classPath, out var cached ) ) return cached;
		if ( !classes.TryGetValue( classPath, out var entry ) ) return null;
		var parent = entry.Parent.Equals( "Core/Object", StringComparison.OrdinalIgnoreCase ) ? null : DefaultsFor( entry.Parent );
		using var stream = files.OpenRead( entry.File );
		using var reader = new ExportReader( stream, entry.Package, entry.Package.Exports[entry.Export] );
		reader.SeekClassDefaults();
		return emitterDefaults[classPath] = UnrealParticleEmitter.Read( reader, entry.Package, entry.PackageName, parent );
	}

	/// <summary>
	/// The light an effect actor carries (KFMonsterFlame's orange flicker), from the class defaults up its chain:
	/// null when its <c>LightType</c> is <c>LT_None</c>.
	/// </summary>
	public EffectLight ReadLight( string effectClass )
	{
		byte? type = null, hue = null, saturation = null;
		float? brightness = null, radius = null;
		try
		{
			// KF's effect classes set the light values they use, so stop at the engine's own classes (whose replication
			// scripts this reader doesn't parse).
			for ( var key = effectClass.Replace( '.', '/' ); key is not null && classes.TryGetValue( key, out var entry ) && entry.PackageName != "Engine"; key = entry.Parent )
			{
				using var stream = files.OpenRead( entry.File );
				using var reader = new ExportReader( stream, entry.Package, entry.Package.Exports[entry.Export] );
				reader.SeekClassDefaults();
				while ( reader.ReadTag( out var tag ) )
				{
					switch ( tag.Name )
					{
						case "LightType": type ??= reader.ReadByte(); break;
						case "LightHue": hue ??= reader.ReadByte(); break;
						case "LightSaturation": saturation ??= reader.ReadByte(); break;
						case "LightBrightness": brightness ??= reader.ReadSingle(); break;
						case "LightRadius": radius ??= reader.ReadSingle(); break;
					}
					stream.Position = tag.End;
				}
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Killing Floor: couldn't read the light of {effectClass}: {e.Message}" );
			return null;
		}
		if ( type is null or 0 ) return null;
		return new EffectLight( type.Value, hue ?? 0, saturation ?? 255, brightness ?? 64, radius ?? 64 );
	}

	bool DerivesFrom( string key, string ancestor )
	{
		for ( int depth = 0; depth < 32 && classes.TryGetValue( key, out var entry ); depth++ )
		{
			if ( entry.Parent.Equals( ancestor, StringComparison.OrdinalIgnoreCase ) ) return true;
			key = entry.Parent;
		}
		return false;
	}
}
