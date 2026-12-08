using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed record AppearancePart( string Skin, string Model )
{
	string Name { get; } = Path.GetFileNameWithoutExtension( Skin ).ToUpperInvariant();
	public char Gender => Name.Length > 4 && (Name.AsSpan( 2 ).StartsWith( "__" ) || Name.AsSpan( 3 ).StartsWith( "__" )) ? Name[0] : default;
	public char Race => Gender != default ? Name[1] : default;
	public char Size { get; } = Path.GetFileName( Model ).StartsWith( "Fat", StringComparison.OrdinalIgnoreCase ) ? 'F'
		: Path.GetFileName( Model ).StartsWith( "Tall", StringComparison.OrdinalIgnoreCase ) ? 'T' : 'A';
	public byte CharacterType( byte fallback )
	{
		var name = Path.GetFileName( Model );
		if ( name.StartsWith( "Avg", StringComparison.OrdinalIgnoreCase ) ) return 0;
		if ( name.StartsWith( "Big", StringComparison.OrdinalIgnoreCase ) ) return 1;
		if ( name.StartsWith( "Fat", StringComparison.OrdinalIgnoreCase ) ) return 2;
		if ( name.StartsWith( "Fem", StringComparison.OrdinalIgnoreCase ) ) return 3;
		if ( name.StartsWith( "Mini", StringComparison.OrdinalIgnoreCase ) ) return 4;
		return fallback;
	}
	public bool MatchesHead( AppearancePart head ) => Gender == default || (Gender == head.Gender && Race == head.Race && head.Name[2] == (Size == 'F' ? 'F' : 'A'));
}

internal sealed class AppearanceSet( AppearancePart[] bodies, AppearancePart[] heads, bool fixedHead, byte requestedGender, byte onlyGender )
{
	public AppearancePart[] Bodies { get; } = bodies.Where( b => fixedHead || heads.Any( b.MatchesHead ) ).ToArray();
	public AppearancePart[] Heads => heads;
	public bool FixedHead => fixedHead;
	public byte RequestedGender => requestedGender;
	public byte OnlyGender => onlyGender;
	public Dictionary<(string Model, char Gender, char Race), PawnSetup> Profiles { get; } = new();

	public PawnSetup FindSetup( string model, char gender, char race )
	{
		if ( Profiles.TryGetValue( (model.ToLowerInvariant(), gender, race), out var setup ) ) return setup;
		// A placement can supply a costume outside its class list. Keep the voice appropriate to that actor.
		foreach ( var profile in Profiles )
			if ( profile.Key.Gender == gender && profile.Key.Race == race ) return profile.Value;
		return null;
	}
}

internal sealed record MapPawn( string Path, PawnSetup Setup, float Scale, string Model, string Head, AppearanceSet Appearances, PawnCatalog.Defaults Defaults );
internal sealed record MeshVariant( string Original, string[] Alternatives, float Chance );

internal struct PopulationBalance
{
	public float Male, Female, Fat, Tall;
	public Vector3 MaleRace, FemaleRace;

	public void Read( ExportReader reader, PropertyTag tag )
	{
		while ( reader.ReadTag( tag, out var field ) )
		{
			switch ( field.Name )
			{
				case "Gender":
				case "RacialMale":
				case "RacialFemale":
					while ( reader.ReadTag( field, out var entry ) )
					{
						ref var race = ref (field.Name == "RacialMale" ? ref MaleRace : ref FemaleRace);
						switch ( entry.Name )
						{
							case "Males": Male = reader.ReadInt32(); break;
							case "Females": Female = reader.ReadInt32(); break;
							case "Whites": race.x = reader.ReadInt32(); break;
							case "Blacks": race.y = reader.ReadInt32(); break;
							case "Mexicans": race.z = reader.ReadInt32(); break;
						}
						reader.BaseStream.Position = entry.End;
					}
					break;
				case "OverallFat": Fat = reader.ReadInt32(); break;
				case "OverallTall": Tall = reader.ReadInt32(); break;
			}
			reader.BaseStream.Position = field.End;
		}
	}
}

internal sealed class MapPopulation( PopulationBalance target )
{
	readonly Dictionary<string, int> bodyUses = new( StringComparer.OrdinalIgnoreCase ), headUses = new( StringComparer.OrdinalIgnoreCase );
	PopulationBalance counts;
	int seed;

	// The level owns the Chameleon sequence, so loading a scene does not consume gameplay randomness.
	float NextFraction()
	{
		seed = (seed * 25173 + 13849) & 0xffff;
		return seed / 65535f;
	}

	public string VariantModel( string model, MeshVariant[] variants )
	{
		foreach ( var variant in variants )
			if ( variant.Original.Equals( model, StringComparison.OrdinalIgnoreCase ) && variant.Alternatives.Length > 0 && NextFraction() <= variant.Chance )
				return variant.Alternatives[(int)(NextFraction() * (variant.Alternatives.Length - 1))];
		return model;
	}

	public (AppearancePart Body, AppearancePart Head) Pick( AppearanceSet set, AppearancePart body, AppearancePart head, byte? requested, char presetGender, char presetRace )
	{
		if ( body is null )
		{
			var total = counts.Male + counts.Female;
			byte gender = set.OnlyGender != 0 ? set.OnlyGender : requested ?? set.RequestedGender;
			bool male = gender == 1;
			if ( gender == 0 )
			{
				male = total > 0 && counts.Male * 100 / total - target.Male < counts.Female * 100 / total - target.Female;
				if ( NextFraction() >= 0.9 ) male = !male;
			}
			var n = male ? counts.Male : counts.Female;
			var diff = n == 0 ? Vector3.Zero : (male ? counts.MaleRace : counts.FemaleRace) * (100 / n) - (male ? target.MaleRace : target.FemaleRace);
			char race = diff.x < diff.y ? (diff.x < diff.z ? 'W' : 'M') : (diff.y < diff.z ? 'B' : 'M');
			char size = total > 0 && counts.Fat * 100 < target.Fat * total && NextFraction() * 100 < target.Fat ? 'F'
				: total > 0 && counts.Tall * 100 < target.Tall * total && NextFraction() * 100 < target.Tall ? 'T' : 'A';
			int rank = int.MaxValue, uses = int.MaxValue;
			foreach ( var part in set.Bodies )
			{
				// Retail relaxes body size, then race, then gender, preferring the least used skin within each pass.
				int priority = part.Gender == (male ? 'M' : 'F') && part.Race == race && part.Size == size ? 0
					: part.Size != 'A' ? 4 : part.Gender != (male ? 'M' : 'F') ? 3 : part.Race != race ? 2 : 1;
				int used = bodyUses.GetValueOrDefault( part.Skin );
				if ( priority > rank || (priority == rank && used >= uses) ) continue;
				(body, rank, uses) = (part, priority, used);
			}
			if ( set.OnlyGender == 0 && set.Bodies.Length > 1 && body.Gender is ('M' or 'F') )
			{
				ref var races = ref (body.Gender == 'M' ? ref counts.MaleRace : ref counts.FemaleRace);
				if ( body.Gender == 'M' ) counts.Male++; else counts.Female++;
				if ( body.Race == 'B' ) races.y++; else if ( body.Race == 'M' ) races.z++; else if ( body.Race == 'W' ) races.x++;
				if ( body.Size == 'F' ) counts.Fat++; else if ( body.Size == 'T' ) counts.Tall++;
			}
		}
		bodyUses[body.Skin] = bodyUses.GetValueOrDefault( body.Skin ) + 1;
		if ( head is null )
		{
			var used = int.MaxValue;
			int best = int.MaxValue;
			foreach ( var part in set.Heads )
			{
				if ( !set.FixedHead && !body.MatchesHead( part ) ) continue;
				var count = headUses.GetValueOrDefault( part.Skin );
				int rank = body.Gender != default || set.FixedHead ? 0 : part.Gender != presetGender ? 2 : part.Race != presetRace ? 1 : 0;
				if ( rank < best || (rank == best && count < used) ) (head, best, used) = (part, rank, count);
			}
		}
		if ( head is not null ) headUses[head.Skin] = headUses.GetValueOrDefault( head.Skin ) + 1;
		return (body, head);
	}
}
