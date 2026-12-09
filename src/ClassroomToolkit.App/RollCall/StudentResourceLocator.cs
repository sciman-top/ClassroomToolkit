using System;
using System.IO;
using ClassroomToolkit.App.Startup;

namespace ClassroomToolkit.App.RollCall;

internal static class StudentResourceLocator
{
    private const string WorkbookFileName = "students.xlsx";
    private const string PhotoFolderName = "student_photos";
    private const string DefaultPhotoClassFolderName = "1班";
    private const string SolutionFileName = "ClassroomToolkit.sln";
    private const string AppDataFolderName = "ClassroomToolkit";
    private const string DataFolderName = "data";

    public static string ResolveStudentWorkbookPath()
    {
        var root = ResolveResourceRoot();
        TryEnsureDirectory(root);
        return Path.Combine(root, WorkbookFileName);
    }

    public static string ResolveStudentPhotoRoot()
    {
        return PrepareStudentPhotoRoot(ResolveResourceRoot());
    }

    internal static string PrepareStudentPhotoRoot(string root)
    {
        var path = Path.Combine(root, PhotoFolderName);
        TryEnsureDirectory(path);
        TryEnsureDirectory(Path.Combine(path, DefaultPhotoClassFolderName));
        return path;
    }

    private static string ResolveResourceRoot()
    {
        if (PortableRuntimeContext.DataDirectory is { } portableDataRoot)
        {
            return portableDataRoot;
        }

        var baseDirectory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        var solutionDir = FindSolutionDirectory(baseDirectory);
        if (!string.IsNullOrWhiteSpace(solutionDir))
        {
            return ResolveDevelopmentDataRoot(solutionDir);
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return baseDirectory;
        }

        var persistentRoot = Path.Combine(localAppData, AppDataFolderName, DataFolderName);
        return ResolveMigratedDataRoot(baseDirectory, persistentRoot);
    }

    // Development runs share the deployed data/ layout; legacy solution-root files are copied in on first run.
    internal static string ResolveDevelopmentDataRoot(string solutionDir)
    {
        var devDataRoot = Path.Combine(solutionDir, DataFolderName);
        return ResolveMigratedDataRoot(solutionDir, devDataRoot);
    }

    internal static string ResolveMigratedDataRoot(string legacyRoot, string targetRoot)
    {
        TryCopyLegacyClassroomData(legacyRoot, targetRoot);
        return File.Exists(Path.Combine(legacyRoot, WorkbookFileName))
            && !File.Exists(Path.Combine(targetRoot, WorkbookFileName))
            ? legacyRoot
            : targetRoot;
    }

    // Package updates replace application directories, so classroom data must live outside them.
    private static void TryCopyLegacyClassroomData(string legacyRoot, string targetRoot)
    {
        try
        {
            if (string.Equals(
                legacyRoot.TrimEnd(Path.DirectorySeparatorChar),
                targetRoot.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var legacyWorkbook = Path.Combine(legacyRoot, WorkbookFileName);
            var persistentWorkbook = Path.Combine(targetRoot, WorkbookFileName);
            if (File.Exists(legacyWorkbook) && !File.Exists(persistentWorkbook))
            {
                Directory.CreateDirectory(targetRoot);
                var pendingWorkbook = persistentWorkbook + ".migration-pending";
                File.Copy(legacyWorkbook, pendingWorkbook, overwrite: true);
                File.Move(pendingWorkbook, persistentWorkbook);
            }

            var legacyPhotos = Path.Combine(legacyRoot, PhotoFolderName);
            var persistentPhotos = Path.Combine(targetRoot, PhotoFolderName);
            if (Directory.Exists(legacyPhotos))
            {
                CopyDirectory(legacyPhotos, persistentPhotos);
            }
        }
        catch (IOException)
        {
            // Preserve legacy data in place when the first-run copy cannot complete.
        }
        catch (UnauthorizedAccessException)
        {
            // Preserve legacy data in place when the target cannot be written.
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            try
            {
                CopyFileWithIntegrity(file, Path.Combine(destination, Path.GetFileName(file)));
            }
            catch (IOException)
            {
                // 单文件被占用/损坏时跳过并继续迁移其余学生照片，避免中止整批迁移。
            }
            catch (UnauthorizedAccessException)
            {
                // 单文件无权限时跳过并继续迁移其余学生照片。
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
            }
            catch (IOException)
            {
                // 单子目录异常不阻断其它班级照片目录迁移。
            }
            catch (UnauthorizedAccessException)
            {
                // 单子目录无权限不阻断其它班级照片目录迁移。
            }
        }
    }

    // 迁移中途被杀/断电会留下半截目标文件，此后 File.Exists 恒真、半截件永久
    // 顶替完好原件且无自动恢复路径：落地临时名再原子换位根除半截终稿。
    // 已存在文件一律跳过——数据目录现状优先于 legacy 是钉定契约（不得覆盖）。
    private static void CopyFileWithIntegrity(string sourceFile, string destinationFile)
    {
        if (File.Exists(destinationFile))
        {
            return;
        }

        var pendingFile = destinationFile + ".migration-pending";
        try
        {
            File.Copy(sourceFile, pendingFile, overwrite: true);
            File.Move(pendingFile, destinationFile);
        }
        finally
        {
            if (File.Exists(pendingFile))
            {
                try
                {
                    File.Delete(pendingFile);
                }
                catch (IOException)
                {
                    // 临时件清理失败不影响主流程。
                }
                catch (UnauthorizedAccessException)
                {
                    // 临时件清理失败不影响主流程。
                }
            }
        }
    }

    internal static string? FindSolutionDirectory(params string?[] starts)
    {
        foreach (var start in starts)
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            DirectoryInfo? current;
            try
            {
                current = new DirectoryInfo(Path.GetFullPath(start));
            }
            catch (ArgumentException)
            {
                continue;
            }
            catch (NotSupportedException)
            {
                continue;
            }
            catch (PathTooLongException)
            {
                continue;
            }

            while (current != null)
            {
                var slnPath = Path.Combine(current.FullName, SolutionFileName);
                if (File.Exists(slnPath))
                {
                    return current.FullName;
                }
                current = current.Parent;
            }
        }
        return null;
    }

    private static void TryEnsureDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
    }

}
