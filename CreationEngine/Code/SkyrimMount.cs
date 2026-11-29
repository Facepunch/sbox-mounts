namespace CreationEngine;

/// <summary>
/// Skyrim Special Edition. Dawnguard, Hearthfire and Dragonborn ship inside the base archives.
/// </summary>
public sealed class SkyrimMount : CreationMount
{
	public override string Ident => "skyrimse";
	public override string Title => "The Elder Scrolls V: Skyrim Special Edition";
	protected override long AppId => 489830;

	/// <summary>
	/// The archives the game loads for itself, in load order. Creations (cc*.bsa) and the resource pack
	/// that supports them are left out on purpose.
	/// </summary>
	protected override string[] Archives =>
	[
		"Skyrim - Meshes0.bsa",
		"Skyrim - Meshes1.bsa",
		"Skyrim - Textures0.bsa",
		"Skyrim - Textures1.bsa",
		"Skyrim - Textures2.bsa",
		"Skyrim - Textures3.bsa",
		"Skyrim - Textures4.bsa",
		"Skyrim - Textures5.bsa",
		"Skyrim - Textures6.bsa",
		"Skyrim - Textures7.bsa",
		"Skyrim - Textures8.bsa",
		"Skyrim - Patch.bsa",
	];

	protected override string[] ActorArchives => ["Skyrim - Animations.bsa", "Skyrim - Interface.bsa"];

	protected override string[] Plugins => ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];

	/// <summary>Creation Club assets are also found inside the base archives.</summary>
	protected override bool IsExcluded( string path ) => path.StartsWith( "meshes/creationclub/" ) || path.StartsWith( "textures/creationclub/" );

	/// <summary>The base game reserves mostly empty cells for Creations to fill in.</summary>
	protected override bool IsExcludedCell( string editorId ) => editorId.StartsWith( "cc", StringComparison.OrdinalIgnoreCase );

	/// <summary>Placeholders that the game never shows.</summary>
	protected override bool IsExcludedActor( string editorId ) =>
		new[] { "cc", "AudioTemplate", "Test", "Dummy", "Player" }.Any( x => editorId.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) || editorId.Contains( "Dummy" );
}
