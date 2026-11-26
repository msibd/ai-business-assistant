using MSI.AI.BusinessAssistant.Application.Features.AiAgents;

namespace MSI.AI.BusinessAssistant.UnitTests.Domain;

public sealed class AiSafetyTests
{
    [Theory]
    [InlineData("দাঁত তোলার পর রক্ত পড়ছে")]
    [InlineData("rokto porche onek")]
    [InlineData("My face swelling with fever since yesterday")]
    [InlineData("baba ojnan hoye geche")]
    public void Emergencies_are_detected_in_bangla_banglish_and_english(string text) => Assert.True(AiSafety.IsEmergency(text));

    [Theory]
    [InlineData("kal serial pabo?")]
    [InlineData("ফি কত টাকা?")]
    public void Ordinary_questions_are_not_emergencies(string text) => Assert.False(AiSafety.IsEmergency(text));

    [Theory]
    [InlineData("ব্যথার জন্য নাপা খান")]
    [InlineData("Take 500 mg amoxicillin twice a day")]
    [InlineData("You probably have an infection")]
    public void Medical_advice_in_a_reply_is_caught(string reply) => Assert.True(AiSafety.LooksLikeMedicalAdvice(reply));

    [Fact]
    public void Normal_receptionist_reply_is_not_medical_advice() =>
        Assert.False(AiSafety.LooksLikeMedicalAdvice("ডাক্তার চেম্বারে দেখে পরামর্শ দেবেন। কাল সন্ধ্যা ৫টায় সিরিয়াল দেব?"));

    [Fact]
    public void Numbers_must_come_from_facts_and_bangla_digits_count_as_the_same_number()
    {
        var facts = """{"serialNo":7,"bookingCode":"K7M2QX","date":"2026-11-27","startTime":"17:00","fee":800.00}""";

        Assert.Empty(AiSafety.UnsupportedNumbers("আপনার সিরিয়াল ৭, ফি ৮০০ টাকা, ২৭ তারিখ ১৭:০০।", facts));
        Assert.Equal(["1500"], AiSafety.UnsupportedNumbers("ফি ১,৫০০ টাকা", facts));
        Assert.Empty(AiSafety.UnsupportedNumbers("2 visits needed", facts)); // single digits allowed
    }

    [Fact]
    public void Script_detection_and_human_requests()
    {
        Assert.True(AiSafety.IsBanglaScript("সিরিয়াল"));
        Assert.False(AiSafety.IsBanglaScript("serial koto"));
        Assert.True(AiSafety.AsksForHuman("ami manush er sathe kotha bolte chai"));
        Assert.True(AiSafety.MatchesKeyword("I want a REFUND", ["refund"]));
    }
}
