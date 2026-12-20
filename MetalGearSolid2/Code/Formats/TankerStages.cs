using System;
using System.Collections.Generic;
using System.Linq;

namespace Mgs2Tanker.Formats;

/// <summary>The 15 Tanker-chapter stage ids and their human-readable area names.</summary>
public static class TankerStages
{
	public static IReadOnlyList<string> All { get; } = new[]
	{
		"w00a", "w00b", "w00c",
		"w01a", "w01b", "w01c", "w01d", "w01e", "w01f",
		"w02a",
		"w03a", "w03b",
		"w04a", "w04b", "w04c",
	};

	static readonly HashSet<string> Set = new( All, StringComparer.OrdinalIgnoreCase );

	public static bool IsTanker( string stageId ) => stageId is not null && Set.Contains( stageId );

	/// <summary>First stage whose id starts with a 3-char prefix like "w01", or null.</summary>
	public static string? FirstWithPrefix( string prefix ) =>
		All.FirstOrDefault( s => s.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) );

	public static string AreaName( string stageId ) => stageId.Length < 3 ? "Unknown" : stageId[..3].ToLowerInvariant() switch
	{
		"w00" => "Aft Deck",
		"w01" => "Deck-A Crew's Quarters",
		"w02" => "Engine Room",
		"w03" => "Deck-2",
		"w04" => "Holds",
		_ => "Unknown",
	};
}
