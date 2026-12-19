using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Linq;
using Microsoft.UI.Xaml;
using TapSync.Services;

namespace TapSync.Views
{
    /// <summary>One step or tip in the getting-started guide.</summary>
    public sealed class GuideStep
    {
        public int Number { get; init; }
        public string NumberText => Number.ToString();
        public string Glyph { get; init; } = "";
        public string Title { get; init; } = "";
        public string Description { get; init; } = "";

        /// <summary>Navigation tag of the page this step happens on, or null.</summary>
        public string? TargetTag { get; init; }
        public string ActionText { get; init; } = "Open";
        public Visibility ActionVisibility => TargetTag == null ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>Opens the step's page (and closes the welcome tour if it is showing).</summary>
        public ICommand NavigateCommand => new RelayCommand(() =>
        {
            if (TargetTag != null) App.Shell?.NavigateTo(TargetTag);
        });
    }

    /// <summary>Minimal ICommand that runs an action.</summary>
    public sealed class RelayCommand : ICommand
    {
        private readonly Action _execute;

        public RelayCommand(Action execute) => _execute = execute;

        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _execute();
    }

    /// <summary>
    /// The text of the getting-started guide. The welcome tour and the guide in Settings both
    /// read from here, so they always say the same thing.
    /// </summary>
    public static class GuideContent
    {
        public const string WhatIsTapSync =
            "TapSync runs access and safety for live events. Every attendee gets an NFC wristband or card. " +
            "Gates check that card against the rules for each zone, so people only get in where and when they're allowed. " +
            "Because every tap is recorded, you can see who is inside and where, and in an emergency, account for everyone.";

        public static IReadOnlyList<GuideStep> HowItWorks { get; } = new List<GuideStep>
        {
            new() { Number = 1, Glyph = "", Title = "Register",
                    Description = "Add attendees one by one or import a CSV list. Each person has a category: General, VIP, Staff or Press." },
            new() { Number = 2, Glyph = "", Title = "Encode",
                    Description = "Write each person's credential to an NFC card or wristband. Lost cards can be revoked and replaced." },
            new() { Number = 3, Glyph = "", Title = "Tap in",
                    Description = "At a gate the card is checked against that zone's rules: category, opening hours and capacity." },
            new() { Number = 4, Glyph = "", Title = "Monitor",
                    Description = "The dashboard and live heatmap show check-ins, crowding and gate activity as it happens." },
            new() { Number = 5, Glyph = "", Title = "Account for everyone",
                    Description = "In an emergency, roll call lists everyone inside by zone so staff can mark them safe or missing." },
        };

        public static IReadOnlyList<GuideStep> SetupSteps { get; } = new List<GuideStep>
        {
            new() { Number = 1, Glyph = "", Title = "Set up the event and staff", TargetTag = "EventAdmin",
                    Description = "Enter the event name, venue, dates and capacity, then add staff accounts with their roles." },
            new() { Number = 2, Glyph = "", Title = "Create zones, gates and rules", TargetTag = "AccessRules",
                    Description = "Add each area of the venue, its gates, who may enter, opening hours and a capacity limit." },
            new() { Number = 3, Glyph = "", Title = "Add your attendees", TargetTag = "Registration",
                    Description = "Import a CSV with FirstName, LastName, Email and Category columns, or add people by hand." },
            new() { Number = 4, Glyph = "", Title = "Encode credentials", TargetTag = "NFCCredentials",
                    Description = "Hand out wristbands: pick an attendee, press Encode and tap a blank card on the reader." },
        };

        public static IReadOnlyList<GuideStep> EventDaySteps { get; } = new List<GuideStep>
        {
            new() { Number = 1, Glyph = "", Title = "Dashboard", TargetTag = "Dashboard",
                    Description = "Check-in progress by category and the latest gate taps." },
            new() { Number = 2, Glyph = "", Title = "Live Heatmap", TargetTag = "Map",
                    Description = "Your zones on a floor plan, coloured by how full they are, with every gate tap as it happens." },
            new() { Number = 3, Glyph = "", Title = "Emergency Roll Call", TargetTag = "RollCall",
                    Description = "Mark people accounted for or missing. Turn on high-contrast mode for use under pressure." },
        };

        /// <summary>What the demo data contains right now, e.g. "10 attendees, 5 zones and 4 staff accounts".</summary>
        public static string DemoDataSummary()
        {
            var data = MockDataService.GetInstance();
            var ev = data.GetCurrentEvent();
            return $"a sample event, {ev.Name}, with {data.GetTotalAttendees(ev.Id)} attendees, " +
                   $"{data.GetZones().Count} zones and {data.GetStaff().Count} staff accounts";
        }

        public const string DemoDataNote =
            "Feel free to change anything. The demo data resets every time TapSync restarts, so you can't break anything.";
    }
}
