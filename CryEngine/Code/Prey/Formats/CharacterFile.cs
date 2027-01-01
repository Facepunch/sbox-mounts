using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Prey.Formats;

using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

/// <summary>What a character is put together from (.cdf): a skeleton, and the skins it wears with their materials.</summary>
internal sealed class CharacterFile
{
	/// <param name="Group">Which part of a robot it is, when there's one for each state that the robot may be in.</param>
	/// <param name="Choice">Which of those states, from whole to wrecked.</param>
	public readonly record struct Skin( string Name, string Mesh, string Material, string Group, int Choice );

	/// <summary>Somewhere on a bone to put a solid part, in metres: in the model, or from how the bone is.</summary>
	public readonly record struct Place( string Bone, bool Relative, Vector3 Position, Quaternion Rotation );

	public const string Kit = "kit", Chassis = "chassis";

	/// <summary>The ones that a robot wears as it takes damage. In the game they're there all along, and hidden.</summary>
	static readonly Dictionary<string, (string Of, string Group, int Choice)> worn = new( StringComparer.OrdinalIgnoreCase )
	{
		["damaged_skin"] = ("skin", Kit, 1), ["broken_skin"] = ("skin", Kit, 2), ["destroyed_skin"] = ("body", Chassis, 1),
	};

	public string Skeleton { get; private init; }
	public List<Skin> Skins { get; } = new();
	public Dictionary<string, Place> Places { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <param name="states">Whether to have how it looks when it's damaged as well.</param>
	public static CharacterFile Read( Func<string, byte[]> read, string path, bool states = false )
	{
		var root = CryXml.Read( read( path ) ?? throw new FileNotFoundException( path ) );
		var file = new CharacterFile { Skeleton = root.Child( "Model" )?["File"] ?? throw new InvalidDataException( $"{path} has no skeleton" ) };
		file.AddSkins( read, root, false, 0, states );
		return file;
	}

	void AddSkins( Func<string, byte[]> read, CryXml root, bool inherited, int depth, bool states )
	{
		var attachments = root.Child( "AttachmentList" )?.Children ?? new();
		foreach ( var attachment in attachments )
		{
			if ( inherited && attachment["Inheritable"] != "1" )
				continue;

			var name = attachment["AName"] ?? "";
			switch ( attachment["Type"] )
			{
				case "CA_CDF" when depth < 4 && read( attachment["CDF"] ) is { } other:
					AddSkins( read, CryXml.Read( other ), true, depth + 1, states );
					break;

				case "CA_BONE" when attachment["BoneName"] is { } bone:
					bool relative = attachment["Position"] is null;
					var prefix = relative ? "Rel" : "";
					var at = attachment.Numbers( $"{prefix}Position", 3 );
					// The game has W first
					var turn = attachment.Numbers( $"{prefix}Rotation", 4 );
					Places.TryAdd( name, new Place( bone, relative, attachment[$"{prefix}Position"] is null ? default : new Vector3( at[0], at[1], at[2] ),
						attachment[$"{prefix}Rotation"] is null ? Quaternion.Identity : Quaternion.Normalize( new Quaternion( turn[1], turn[2], turn[3], turn[0] ) ) ) );
					break;

				// Hidden ones are the foam that sticks to it, for when it's been hit with the GLOO cannon
				case "CA_SKIN" when attachment["Binding"] is { } mesh:
					bool hidden = ((int)attachment.Number( "Flags", 0 ) & 1) != 0;
					var (group, choice) = ((string)null, 0);
					if ( states && worn.TryGetValue( name, out var state ) )
						(group, choice) = (state.Group, state.Choice);
					else if ( states && worn.Where( x => x.Value.Of.Equals( name, StringComparison.OrdinalIgnoreCase ) && attachments.Any( y => x.Key.Equals( y["AName"], StringComparison.OrdinalIgnoreCase ) ) ).Select( x => x.Value.Group ).FirstOrDefault() is { } of )
						group = of;
					if ( hidden && group is null )
						break;
					// One that names none has its own, of the same name
					var material = attachment["Material"] is { Length: > 0 } named ? named : mesh.EndsWith( ".skin", StringComparison.OrdinalIgnoreCase ) ? mesh[..^5] : null;
					if ( material is not null && !material.EndsWith( ".mtl", StringComparison.OrdinalIgnoreCase ) )
						material += ".mtl";
					Skins.Add( new Skin( name, mesh, material, group, choice ) );
					break;
			}
		}
	}
}
