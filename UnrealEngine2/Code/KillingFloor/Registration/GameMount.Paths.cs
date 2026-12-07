using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.KillingFloor;

/// <summary>
/// Maps UnrealScript object references (<c>Package.Group.Name</c>) to the resource paths the shared
/// package registration created for them (see <see cref="Base.GameMount"/>.AddPackages).
/// </summary>
public sealed partial class GameMount
{
	// Material classes the base registration files under materials/&lt;Class&gt;/... (plain textures go straight under materials/).
	static readonly string[] MaterialClasses = [ "Combiner", "Shader", "FinalBlend", "TexPanner", "TexScaler", "TexOscillator", "TexRotator", "TexEnvMap", "ColorModifier", "TexCoordSource", "OpacityModifier", "MaterialSwitch", "VertexColor" ];
	readonly Dictionary<string, string> materialCache = new( StringComparer.OrdinalIgnoreCase );

	static string Slashed( string objectRef ) => objectRef.Replace( '.', '/' );

	/// <summary>
	/// <c>KF_Weapons_Trip.9mm_Trip</c> becomes <c>models/KF_Weapons_Trip/9mm_Trip.vmdl</c>. Not checked: catalogs are built
	/// while mounting, so loaders check <see cref="Exists"/> when they build their resource.
	/// </summary>
	internal static string ModelPath( string objectRef ) => string.IsNullOrEmpty( objectRef ) ? null : $"models/{Slashed( objectRef )}.vmdl";

	/// <summary>True if a relative mount path names a registered resource.</summary>
	internal bool Exists( string path ) => path is not null && GetByPath( Url( path ) ) is not null;

	/// <summary>Resolves material references once resources are registered (call from loaders, not while mounting).</summary>
	internal string[] ResolveMaterials( (string Ref, string Type)[] refs ) => refs is null ? null : System.Array.ConvertAll( refs, r => ResolveMaterial( r.Ref, r.Type ) );

	/// <summary>The mounted material for a texture or material object, trying the class folders when the reference is untyped.</summary>
	internal string ResolveMaterial( string objectRef, string type = null )
	{
		if ( string.IsNullOrEmpty( objectRef ) ) return null;
		var key = $"{type}|{objectRef}";
		if ( materialCache.TryGetValue( key, out var cached ) ) return cached;
		var name = Slashed( objectRef );
		string found = null;
		foreach ( var candidate in Candidates() )
		{
			if ( GetByPath( $"mount://{Ident}/{candidate}" ) is null ) continue;
			found = candidate;
			break;
		}
		// A few KF scripts name the wrong group (CamoShotgun's skin is in "Weapons", not "Shotguns"): UE2 still finds
		// the object by package and name, so do the same.
		found ??= FindIgnoringGroup( objectRef, Sandbox.Mounting.ResourceType.Material, "materials" );
		return materialCache[key] = found;

		IEnumerable<string> Candidates()
		{
			if ( type is not null && !type.Equals( "Texture", StringComparison.OrdinalIgnoreCase ) ) yield return $"materials/{type}/{name}.vmat";
			yield return $"materials/{name}.vmat";
			foreach ( var cls in MaterialClasses ) yield return $"materials/{cls}/{name}.vmat";
		}
	}

	readonly Dictionary<Sandbox.Mounting.ResourceType, Dictionary<string, string>> byPackageAndName = new();

	/// <summary>
	/// A resource by package and name, ignoring the group: some KF references leave it out or name the wrong one
	/// (<c>KF_ChainsawSnd.Chainsaw_Idle1</c> is in group <c>IdleBase</c>; CamoShotgun's skin is in "Weapons", not
	/// "Shotguns"), and UE2 still finds the object. Returns the relative mount path, or null.
	/// </summary>
	internal string FindIgnoringGroup( string objectRef, Sandbox.Mounting.ResourceType type, string folder )
	{
		var parts = objectRef.Split( '.' );
		if ( parts.Length < 2 ) return null;
		if ( !byPackageAndName.TryGetValue( type, out var index ) )
		{
			byPackageAndName[type] = index = new( StringComparer.OrdinalIgnoreCase );
			foreach ( var entry in GetAll( type ) )
			{
				// <folder>/[Class/]Package/[Group/]Name.ext
				var segments = entry.Path.Split( '/', StringSplitOptions.RemoveEmptyEntries );
				int start = Array.FindIndex( segments, s => s.Equals( folder, StringComparison.OrdinalIgnoreCase ) ) + 1;
				if ( start <= 0 || segments.Length - start < 2 ) continue;
				if ( Array.Exists( MaterialClasses, c => c.Equals( segments[start], StringComparison.OrdinalIgnoreCase ) ) ) start++;
				if ( segments.Length - start < 2 ) continue;
				var name = System.IO.Path.GetFileNameWithoutExtension( segments[^1] );
				var relative = entry.Path[entry.Path.IndexOf( folder + "/", StringComparison.OrdinalIgnoreCase )..];
				index.TryAdd( $"{segments[start]}|{name}", relative );
			}
		}
		return index.GetValueOrDefault( $"{parts[0]}|{parts[^1]}" );
	}

	/// <summary>The mounted texture for <c>Package.Group.Name</c>, allowing for a missing or wrong group; null if none.</summary>
	internal string ResolveTexture( string objectRef )
	{
		if ( string.IsNullOrEmpty( objectRef ) ) return null;
		var path = $"textures/{Slashed( objectRef )}.vtex";
		return Exists( path ) ? path : FindIgnoringGroup( objectRef, Sandbox.Mounting.ResourceType.Texture, "textures" );
	}

	/// <summary>
	/// A <see cref="ModelPath"/> that exists, allowing for a missing group as UE2's <c>DynamicLoadObject</c> does
	/// (<c>KF_pickups2_Trip.Pipebomb_Pickup</c> is in group <c>Supers</c>); null if none.
	/// </summary>
	internal string ResolveModel( string modelPath )
	{
		if ( modelPath is null || Exists( modelPath ) ) return modelPath;
		var objectRef = modelPath["models/".Length..^".vmdl".Length].Replace( '/', '.' );
		return FindIgnoringGroup( objectRef, Sandbox.Mounting.ResourceType.Model, "models" );
	}

	/// <summary><c>KF_9MMSnd.9mm_Fire</c> becomes <c>sounds/KF_9MMSnd/9mm_Fire.vsnd</c> (unchecked, see <see cref="ModelPath"/>).</summary>
	internal static string SoundPath( string objectRef ) => string.IsNullOrEmpty( objectRef ) ? null : $"sounds/{Slashed( objectRef )}.vsnd";

	/// <summary>Full <c>mount://</c> URL for a relative mount path.</summary>
	internal string Url( string path ) => path is null ? null : $"mount://{Ident}/{path}";
}
