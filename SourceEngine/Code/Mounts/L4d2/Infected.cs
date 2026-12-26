namespace Source1.Valve;

public sealed partial class Left4Dead2
{
	protected internal override string[] VoicePatterns( string prefix, VoiceLine line ) => Left4Dead.InfectedVoice( prefix, line );

	internal override Texture CreateSpecialTexture( SourceTexture source, string path, string name ) => Left4Dead.CreateBile( this, source, path, name );
}
