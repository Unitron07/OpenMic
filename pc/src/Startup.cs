using System;
using System.Security;
using Microsoft.Win32;

namespace OpenMic
{
    /// <summary>Starting with Windows, through the current user's Run key. Needs no administrator rights.</summary>
    static class Startup
    {
        public const string Argument = "--startup";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        // Where Task Manager and Windows Settings remember that the user switched an entry off.
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        /// <summary>Copies on another port (for development) get an entry of their own.</summary>
        public static string Name = "OpenMic";

        static string Command { get { return "\"" + System.Windows.Forms.Application.ExecutablePath + "\" " + Argument; } }

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey))
                        if (run == null || run.GetValue(Name) == null) return false;
                    using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                    {
                        byte[] state = approved == null ? null : approved.GetValue(Name) as byte[];
                        return state == null || state.Length == 0 || (state[0] & 1) == 0; // odd means switched off
                    }
                }
                catch (SecurityException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>Returns false if Windows did not allow the change.</summary>
        public static bool Set(bool on)
        {
            try
            {
                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) run.SetValue(Name, Command);
                    else run.DeleteValue(Name, false);
                }
                using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                    if (approved != null) approved.DeleteValue(Name, false);
                return true;
            }
            catch (SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>Points the entry at this file, in case a newer version was put somewhere else.</summary>
        public static void Refresh()
        {
            try
            {
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (run != null && run.GetValue(Name) != null && !Command.Equals(run.GetValue(Name))) run.SetValue(Name, Command);
            }
            catch (SecurityException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
