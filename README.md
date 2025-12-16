
# MySQL Copy Tool

A Windows Forms application to copy tables and views between MySQL databases, or generate SQL scripts for backup/migration.

## Features

- **Copy Objects**: Selectively copy tables and views from a Source to a Destination database.
- **Generate Script**: Create a `.sql` file containing Schema Creation (Create Table/View) and Data Insertion (Insert statements) for selected objects.
- **Interactive Mode**: Option to prompt for confirmation before processing each table/view.
- **Progress Tracking**: Visual feedback with green highlighting for completed items.
- **Options**:
  - Recreate objects (DROP & CREATE)
  - Copy Data (Bulk Insert)
  - Create Destination Schema
  - Disable Foreign Key Checks during copy

## Prerequisites

- .NET 8.0 SDK or Runtime
- Access to Source and Destination MySQL databases

## Usage

1. **Launch the Application**: Run the executable or start via `dotnet run`.
2. **Connect**:
   - Enter the **Source Connection String**.
   - Enter the **Destination Connection String** (if copying directly).
   - Click **Load Objects** to fetch tables and views from the source.
3. **Select Objects**:
   - Check the boxes for the tables/views you wish to process.
   - Use 'Select All' or 'Clear All' for convenience.
4. **Configure Options**:
   - **Interactive (Prompt each)**: Check this to manually confirm each object (useful for creating tables one by one).
   - **Recreate objects**: Check to continuously drop and recreate tables if they exist.
   - **Copy data**: Uncheck if you only want the schema (structure).
5. **Execute**:
   - **Copy Selected**: Directly copies structure and data to the destination database.
   - **Gen Script**: Prompts to save a `.sql` file containing the script for the selected objects.

## Build

```bash
dotnet build
```

## License

Private / Internal Tool.
