using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>
/// A line of the game's HUD text, drawn from the font file in its pack: mounts can't add to the fonts s&box's own text
/// uses. <paramref name="Size"/> and <paramref name="Spacing"/> are the DynamicFont's, in pixels of the game's 1280 × 720
/// UI canvas.
/// </summary>
public sealed record CrueltySquadHudText( string Path, string Font, string Text, int Size, int Spacing = 0 )
{
	const string MingLiU = "Fonts/MingLiU-ExtB-01.ttf";
	const string GameFont = "Fonts/gamefont(1).ttf";

	/// <summary>How much bigger than on the canvas it's drawn, to stay sharp on big screens.</summary>
	internal const int Oversampling = 4;

	/// <summary>Room round the line in its texture, in canvas pixels.</summary>
	internal const int Padding = 4;

	public static readonly CrueltySquadHudText Reload = new( "ui/text/reload.vtex", GameFont, "Reload", 16, 4 );
	public static readonly CrueltySquadHudText ToxicCrisis = new( "ui/text/toxic_crisis.vtex", MingLiU, "TOXIC CRISIS", 82 );
	public static readonly CrueltySquadHudText Flushing = new( "ui/text/flushing.vtex", MingLiU, "FLUSHING BIOLOGICAL SYSTEMS", 39 );

	public static readonly CrueltySquadHudText[] All = [Reload, ToxicCrisis, Flushing];

	/// <summary>Draws the line with its top left at <paramref name="position"/> on the screen, each canvas pixel <paramref name="scale"/> big.</summary>
	public void Draw( Painter painter, Vector2 position, Vector2 scale, Color color )
	{
		var texture = Texture.Load( $"mount://crueltysquad/{Path}" );
		if ( !texture.IsValid() )
			return;
		painter.Texture( texture, new Rect( position - scale * Padding, texture.Size / Oversampling * scale ), color );
	}
}

/// <summary>Draws a HUD line's texture: white, with the letters in alpha.</summary>
sealed class HudTextLoader( CrueltySquadHudText text ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load()
	{
		if ( Host.Pack.Find( text.Font ) is not { } entry )
			return null;

		var font = new TrueTypeFont( ( offset, length ) => Host.Pack.Read( entry, offset, length ) );
		var line = font.Draw( text.Text, text.Size, text.Spacing, CrueltySquadHudText.Oversampling, CrueltySquadHudText.Padding );
		var rgba = new byte[line.Coverage.Length * 4];
		for ( var i = 0; i < line.Coverage.Length; i++ )
		{
			rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = 255;
			rgba[i * 4 + 3] = line.Coverage[i];
		}
		return Texture.Create( line.Width, line.Height )
			.WithName( Path )
			.WithData( rgba )
			.WithMips()
			.Finish();
	}
}
