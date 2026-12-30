using System.Text;
using Kanti.Tts.Text;

namespace Kanti.Tts.Tests;

/// <summary>
/// A few texts of each kind with their phonemes written out, to show where reading goes wrong. The C version wrote the expected strings
/// (tools/reference.c). These are the phonemes before questions such as "What time is it?" get a falling end; SoundReferenceTests covers
/// that.
/// </summary>
public sealed class PhonemeTests
{
    // The symbols behind the padding symbol, in the order of their numbers.
    private const string Symbols = " !\",.:;?abdefhijklmnopstuvwzæðŋɐɑɔəɚɛɜɡɪɹɾʃʊʌʒʔˈˌːθᵻ";

    [Theory]
    [InlineData("It costs $3.50.", "ɪt kˈɔːsts θɹˈiː dˈɑːlɚz ænd fˈɪfti sˈɛnts.")]
    [InlineData("Meet me at 7:30 pm.", "mˈiːt miː æt sˈɛvən θˈɜːɾi pˌiːˈɛm.")]
    [InlineData("He was born in 1984.", "hiː wʌz bˈɔːɹn ɪn nˈaɪntin ˈeɪɾi fˈɔːɹ.")]
    [InlineData(
        "The 2nd of 15 ran 12.5% faster.",
        "ðə sˈɛkənd ʌv fɪftˈiːn ɹˈæn twˈɛlv pˈɔɪnt fˈaɪv pɚsˈɛnt fˈæstɚ."
    )]
    [InlineData(
        "Call 555-867-5309.",
        "kˈɔːl fˈaɪv fˈaɪv fˈaɪv, ˈeɪt sˈɪks sˈɛvən, fˈaɪv θɹˈiː zˈɪɹoʊ nˈaɪn."
    )]
    [InlineData("See you Thurs, Sept. 3.", "sˈiː juː θˈɜːzdeɪ, sɛptˈɛmbɚ θɹˈiː.")]
    [InlineData("World War II and Henry VIII.", "wˈɜːld wˈɔːɹ tˈuː ænd hˈɛnɹi ðɪ ˈeɪtθ.")]
    [InlineData("Dr. Smith lives on Main St.", "dˈɑːktɚ smˈɪθ lˈɪvz ɔn mˈeɪn stɹˈiːt.")]
    [InlineData("It is 5 km, or 3 ft.", "ɪt ɪz fˈaɪv kɪlˈɑːmɪɾɚz, ɔːɹ θɹˈiː fˈiːt.")]
    [InlineData("I read it, and I will read it again.", "aɪ ɹˈiːd ɪt, ænd aɪ wɪl ɹˈiːd ɪt əɡˈɛn.")]
    [InlineData("NASA and the FBI use USB.", "nˈæsə ænd ðə ˌɛfbˌiːˈaɪ jˈuːs jˌuːˌɛsbˈiː.")]
    [InlineData("The end of the user guide.", "ðɪ ˈɛnd ʌv ðə jˈuːzɚ ɡˈaɪd.")]
    [InlineData("It is -4°C today.", "ɪt ɪz mˈaɪnəs fˈɔːɹ dᵻɡɹˈiːz sˈɛlsiəs tədˈeɪ.")]
    [InlineData(
        "Model MTP-33A, I2C bus.",
        "mˈɑːdəl ˌɛmtˌiːpˈiː θˈɜːɾi θɹˈiː ˈeɪ, ˈaɪ skwˈɛɹd sˈiː bˈʌs."
    )]
    [InlineData(
        "\"Wait... really?!\" she asked; then left: alone,",
        "wˈeɪt. ɹˈɪli?! ʃiː ˈæskt; ðˈɛn lˈɛft: əlˈoʊn,"
    )]
    [InlineData(
        "I paid $1.01, not $2.50.",
        "aɪ pˈeɪd wˈʌn dˈɑːlɚ ænd wˈʌn sˈɛnt, nˌɑːt tˈuː dˈɑːlɚz ænd fˈɪfti sˈɛnts."
    )]
    [InlineData(
        "From 2090 to 2100.", // years end at 2099
        "fɹʌm twˈɛnti nˈaɪnti tə tˈuː θˈaʊzənd wˈʌn hˈʌndɹᵻd."
    )]
    [InlineData("The honest man waited the hour.", "ðɪ ˈɑːnəst mˈæn wˈeɪɾᵻd ðɪ ˈaʊɚ.")]
    [InlineData(
        "Call +44 20 7946.",
        "kˈɔːl plˈʌs fˈɔːɹ fˈɔːɹ, tˈuː zˈɪɹoʊ, sˈɛvən nˈaɪn fˈɔːɹ sˈɪks."
    )]
    [InlineData(
        "Our IV line, our XL shirt.", // letters, not Roman numbers
        "aʊɚ ˌaɪvˈiː lˈaɪn, aʊɚ ˌɛksˈɛl ʃˈɜːt."
    )]
    [InlineData("T£€555", "tˈiː ˈoʊ fˈaɪv hˈʌndɹᵻd fˈɪfti fˈaɪv")] // odd, but so does C
    [InlineData("i$£655", "aɪ ˈoʊ sˈɪks hˈʌndɹᵻd fˈɪfti fˈaɪv")]
    public void ReadsAsTheCVersionDoes(string text, string expected)
    {
        StringBuilder ipa = new();
        foreach (byte id in new SpokenText().GetPhonemes(text))
        {
            if (id != Phoneme.Pad)
                ipa.Append(Symbols[id - 1]);
        }
        Assert.Equal(expected, ipa.ToString());
    }
}
