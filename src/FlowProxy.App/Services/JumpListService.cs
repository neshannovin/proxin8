using System.Windows;
using System.Windows.Shell;

namespace FlowProxy.App.Services;

/// <summary>
/// Configures Windows taskbar Jump List entries for quick navigation.
/// </summary>
public static class JumpListService
{
    /// <summary>Applies Jump List tasks to the current application.</summary>
    public static void Configure()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        var jumpList = new JumpList();
        jumpList.JumpItems.Add(new JumpTask
        {
            Title = "اجرای جدید",
            Description = "باز کردن بخش اجرا",
            ApplicationPath = exePath,
            Arguments = "--view run",
            CustomCategory = "دسترسی سریع"
        });
        jumpList.JumpItems.Add(new JumpTask
        {
            Title = "استخر پروکسی",
            Description = "مدیریت و امتیازدهی پروکسی‌ها",
            ApplicationPath = exePath,
            Arguments = "--view pool",
            CustomCategory = "دسترسی سریع"
        });
        jumpList.JumpItems.Add(new JumpTask
        {
            Title = "ویرایشگر جریان",
            Description = "طراحی مراحل و انتخابگرها",
            ApplicationPath = exePath,
            Arguments = "--view flow",
            CustomCategory = "دسترسی سریع"
        });

        JumpList.SetJumpList(Application.Current, jumpList);
    }
}
