using System.Windows;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Core.Personalization.Learning;

namespace AutoEqualizer.SoundDna;

/// <summary>Starts a suggestion at the intensity the user usually takes it with, and learns from what they use.</summary>
public partial class AssistantWindow
{
    private Guid? _output; // What was in use when the window opened. A choice only counts there.
    private int? _start;
    private string _startText = "";
    private bool _byApp; // The slider moves by itself.
    private bool _moved;
    private Genre? _usualGenre;
    private bool _sessionPreview;
    private (SoundSuggestion Suggestion, Genre? Genre, int Percent)? _turnedDown;

    private int Intensity => (int)Math.Round(Strength.Value);

    private void StartUsual()
    {
        _output = _host.Usual?.Output;
        _quick.Changed += () =>
        {
            if (_suggestion is null || _quick.Picked is not { } picked) return;
            // It counts once it's clear that the user doesn't use it after all.
            _turnedDown = picked == BlindAnswer.Original ? (_suggestion, _host.Genre, Intensity) : null;
        };
    }

    private void SetStrength(int percent)
    {
        _byApp = true;
        Strength.Value = percent;
        _byApp = false;
    }

    /// <param name="inUse">It's the session in use, so it stays at the intensity it has.</param>
    private void StartAtUsual(SoundSuggestion suggestion, bool inUse)
    {
        if (_turnedDown?.Suggestion.Description != suggestion.Description) CountTurnedDown();
        _moved = false;
        OfferAnswer.Visibility = Visibility.Collapsed;
        _sessionPreview = inUse;
        RefreshUsual(suggestion);
    }

    private void RefreshUsual(SoundSuggestion suggestion)
    {
        var genre = _host.Genre;
        _usualGenre = genre;
        _start = _host.Usual?.StartFor(suggestion, genre);
        // Another request doesn't inherit the intensity of the last one: it would count as chosen for it.
        if (!_sessionPreview && !_moved && _host.Usual?.Enabled == true) SetStrength(_start ?? 100);
        var here = suggestion.Changes.Count == 1 && _host.Usual?.Usual.Any(u => u.Change == suggestion.Changes[0] && u.Genre == genre) == true
            ? $" in {genre!.Value.DisplayName()}" : "";
        _startText = suggestion.Changes.Count == 1 ? $"what you usually choose for this{here}" : "based on what you usually choose";
        ShowUsual();
    }

    private void ShowUsual()
    {
        UsualLine.Visibility = Shown(_start is < 100);
        if (_start is { } start)
        {
            var there = Intensity == start;
            UsualText.Text = there ? $"Starts at {start}%, {_startText}" : $"At {start}% it’s {_startText}";
            UsualButton.Content = there ? "Full strength" : $"Back to {start}%";
        }
        Offer.Visibility = Shown(_moved && _suggestion is { } suggestion && _host.Usual?.CanOffer == true && UsualStrengths.Teaches(suggestion, _host.Genre));
    }

    private void OnUsual(object sender, RoutedEventArgs e) => Strength.Value = Intensity == _start ? 100 : _start!.Value;

    private void OnOfferYes(object sender, RoutedEventArgs e) => AnswerOffer(true);
    private void OnOfferNo(object sender, RoutedEventArgs e) => AnswerOffer(false);

    private void AnswerOffer(bool on)
    {
        var saved = _host.Usual!.SetEnabled(on);
        OfferAnswer.Text = !saved ? "Couldn’t save your answer. Try again."
            : on ? "On. You can see and forget what it learns in Settings." : "OK, it won’t ask again. You can turn it on in Settings.";
        OfferAnswer.Visibility = Visibility.Visible;
        ShowUsual();
        if (saved) UseButton.Focus(); // The button that was pressed is gone.
    }

    /// <summary>The user keeps it for the session.</summary>
    private void CountUse()
    {
        _turnedDown = null;
        // Adjusting the session in use is the same choice again.
        var before = _host.Session is { } session && session.Suggestion.Description == _suggestion!.Description ? (int?)Math.Round(session.Intensity * 100) : null;
        _host.Usual?.Used(_output, _suggestion!, _host.Genre, Intensity, before);
    }

    private void CountTurnedDown()
    {
        if (_turnedDown is not { } turned) return;
        _turnedDown = null;
        _host.Usual?.TurnedDown(_output, turned.Suggestion, turned.Genre, turned.Percent);
    }
}
