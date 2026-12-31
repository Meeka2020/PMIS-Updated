# PMIS_Development database backup

`PMIS_Development.7z` contains a full SQL Server backup of the local `PMIS_Development` database. The archive requires the password supplied privately by the database owner.

1. Download `PMIS_Development.7z` and extract the `.bak` file with an archive utility that supports encrypted 7z archives.
2. Connect to a compatible SQL Server instance in SQL Server Management Studio. The source used SQL Server 17.x LocalDB. For a local Windows install, connect to `(localdb)\MSSQLLocalDB` using Windows Authentication.
3. Right-click **Databases**, select **Restore Database**, choose **Device**, and add the extracted `.bak` file.
4. Choose a new destination name, such as `PMIS_Development_Restored`. On the **Files** page, relocate the data and log files to the destination machine's SQL Server data folder and use distinct filenames.
5. Restore the backup. To open the restored data in PMIS, set `ConnectionStrings__PMISConnection` to the destination Server and Database before starting the app.

The backup includes PMIS accounts and application data. Share the archive password and extracted database only with authorized recipients.
