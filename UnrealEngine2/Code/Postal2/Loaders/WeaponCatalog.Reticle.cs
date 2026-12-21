using Sandbox;
using System;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	internal readonly record struct Reticle( string Texture, Color Color, float Scale, bool HideOnReload = false )
	{
		public void Apply( Weapon weapon, string mount )
		{
			if ( Texture is null ) return;
			weapon.CrosshairTexture = Sandbox.Texture.Load( $"mount://{mount}/textures/{Texture}.vtex" );
			weapon.CrosshairTint = Color;
			weapon.CrosshairScale = Scale;
			weapon.HideCrosshairOnReload = HideOnReload;
		}
	}

	Reticle ReadReticle( BaseFileSystem files )
	{
		var player = classes["Postal2Game/P2Player"];
		var (owner, path, package) = player.Source;
		using var stream = files.OpenRead( path );
		using var reader = new ExportReader( stream, package, player.Export );
		reader.SeekClassDefaults();
		string[] classic = new string[9], modern = new string[8];
		int index = 0, group = 0, red = 255, green = 255, blue = 255, alpha = 255;
		float scale = 1;
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Reticles" when (uint)tag.ArrayIndex < classic.Length: classic[tag.ArrayIndex] = package.ObjectPath( reader.ReadIndex(), owner ); break;
				case "NewReticles" when (uint)tag.ArrayIndex < modern.Length: modern[tag.ArrayIndex] = package.ObjectPath( reader.ReadIndex(), owner ); break;
				case "ReticleGroup": group = reader.ReadInt32(); break;
				case "ReticleNum": index = reader.ReadInt32(); break;
				case "ReticleAlpha": alpha = reader.ReadInt32(); break;
				case "ReticleRed": red = reader.ReadInt32(); break;
				case "ReticleGreen": green = reader.ReadInt32(); break;
				case "ReticleBlue": blue = reader.ReadInt32(); break;
				case "ReticleSize": scale = reader.ReadSingle(); break;
			}
			stream.Position = tag.End;
		}

		// The shipping user defaults override the compiled reticle selection and opacity.
		if ( files.FileExists( "System/DefUser.ini" ) )
		{
			using var ini = new StreamReader( files.OpenRead( "System/DefUser.ini" ) );
			bool playerSection = false;
			while ( ini.ReadLine() is { } line )
			{
				if ( line.StartsWith( '[' ) )
				{
					if ( playerSection ) break;
					playerSection = line.Equals( "[Postal2Game.P2Player]", StringComparison.OrdinalIgnoreCase );
				}
				if ( !playerSection ) continue;
				int split = line.IndexOf( '=' );
				if ( split < 0 || !int.TryParse( line.AsSpan( split + 1 ), out var value ) ) continue;
				if ( line.AsSpan( 0, split ).Equals( "ReticleNum", StringComparison.OrdinalIgnoreCase ) ) index = value;
				else if ( line.AsSpan( 0, split ).Equals( "ReticleAlpha", StringComparison.OrdinalIgnoreCase ) ) alpha = value;
			}
		}
		var textures = group == 0 ? classic : modern;
		var color = group == 0 ? Color.White : new Color( red / 255f, green / 255f, blue / 255f );
		return new( (uint)index < textures.Length ? textures[index] : null, color.WithAlpha( alpha / 255f ), scale );
	}
}
