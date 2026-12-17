using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FantasySentiment.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class BlueskyInitial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnalysisSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Season = table.Column<int>(type: "integer", nullable: false),
                    Week = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TotalPosts = table.Column<int>(type: "integer", nullable: false),
                    TotalComments = table.Column<int>(type: "integer", nullable: false),
                    TotalPlayerMentions = table.Column<int>(type: "integer", nullable: false),
                    UniquePlayersMentioned = table.Column<int>(type: "integer", nullable: false),
                    ProcessingDurationMs = table.Column<double>(type: "double precision", nullable: false),
                    CommentsPerSecond = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalysisSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Players",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Team = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Position = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Players", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DiscussionThreads",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SnapshotId = table.Column<int>(type: "integer", nullable: true),
                    SourceId = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    FeedName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Title = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CommentCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscussionThreads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiscussionThreads_AnalysisSnapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "AnalysisSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PlayerAliases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PlayerId = table.Column<int>(type: "integer", nullable: false),
                    Alias = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerAliases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlayerAliases_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayerSnapshots",
                columns: table => new
                {
                    PlayerId = table.Column<int>(type: "integer", nullable: false),
                    Timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    MentionCount = table.Column<int>(type: "integer", nullable: false),
                    ScoredMentionCount = table.Column<int>(type: "integer", nullable: false),
                    MentionOnlyCount = table.Column<int>(type: "integer", nullable: false),
                    SentimentCoverage = table.Column<double>(type: "double precision", nullable: false),
                    HasScoredSentiment = table.Column<bool>(type: "boolean", nullable: false),
                    PositiveCount = table.Column<int>(type: "integer", nullable: false),
                    NegativeCount = table.Column<int>(type: "integer", nullable: false),
                    NeutralCount = table.Column<int>(type: "integer", nullable: false),
                    RawSentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    SentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    CommunitySentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    TotalLikes = table.Column<int>(type: "integer", nullable: false),
                    TotalLikeWeight = table.Column<double>(type: "double precision", nullable: false),
                    AverageLikeWeight = table.Column<double>(type: "double precision", nullable: false),
                    SampleStrengthScore = table.Column<double>(type: "double precision", nullable: false),
                    Confidence = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AddCount = table.Column<int>(type: "integer", nullable: false),
                    DropCount = table.Column<int>(type: "integer", nullable: false),
                    StartCount = table.Column<int>(type: "integer", nullable: false),
                    SitCount = table.Column<int>(type: "integer", nullable: false),
                    BuyCount = table.Column<int>(type: "integer", nullable: false),
                    SellCount = table.Column<int>(type: "integer", nullable: false),
                    HoldCount = table.Column<int>(type: "integer", nullable: false),
                    InjuryCount = table.Column<int>(type: "integer", nullable: false),
                    HypeCount = table.Column<int>(type: "integer", nullable: false),
                    PanicCount = table.Column<int>(type: "integer", nullable: false),
                    BuzzScore = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerSnapshots", x => new { x.PlayerId, x.Timestamp });
                    table.ForeignKey(
                        name: "FK_PlayerSnapshots_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SnapshotPlayerAggregates",
                columns: table => new
                {
                    SnapshotId = table.Column<int>(type: "integer", nullable: false),
                    PlayerId = table.Column<int>(type: "integer", nullable: false),
                    MentionCount = table.Column<int>(type: "integer", nullable: false),
                    ScoredMentionCount = table.Column<int>(type: "integer", nullable: false),
                    MentionOnlyCount = table.Column<int>(type: "integer", nullable: false),
                    SentimentCoverage = table.Column<double>(type: "double precision", nullable: false),
                    HasScoredSentiment = table.Column<bool>(type: "boolean", nullable: false),
                    PositiveCount = table.Column<int>(type: "integer", nullable: false),
                    NegativeCount = table.Column<int>(type: "integer", nullable: false),
                    NeutralCount = table.Column<int>(type: "integer", nullable: false),
                    RawSentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    SentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    CommunitySentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    TotalLikes = table.Column<int>(type: "integer", nullable: false),
                    TotalLikeWeight = table.Column<double>(type: "double precision", nullable: false),
                    AverageLikeWeight = table.Column<double>(type: "double precision", nullable: false),
                    SampleStrengthScore = table.Column<double>(type: "double precision", nullable: false),
                    Confidence = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AddCount = table.Column<int>(type: "integer", nullable: false),
                    DropCount = table.Column<int>(type: "integer", nullable: false),
                    StartCount = table.Column<int>(type: "integer", nullable: false),
                    SitCount = table.Column<int>(type: "integer", nullable: false),
                    BuyCount = table.Column<int>(type: "integer", nullable: false),
                    SellCount = table.Column<int>(type: "integer", nullable: false),
                    HoldCount = table.Column<int>(type: "integer", nullable: false),
                    InjuryCount = table.Column<int>(type: "integer", nullable: false),
                    HypeCount = table.Column<int>(type: "integer", nullable: false),
                    PanicCount = table.Column<int>(type: "integer", nullable: false),
                    DiscussionShare = table.Column<double>(type: "double precision", nullable: false),
                    PositiveImpact = table.Column<double>(type: "double precision", nullable: false),
                    NegativeImpact = table.Column<double>(type: "double precision", nullable: false),
                    NetImpact = table.Column<double>(type: "double precision", nullable: false),
                    ImpactScore = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SnapshotPlayerAggregates", x => new { x.SnapshotId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_SnapshotPlayerAggregates_AnalysisSnapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "AnalysisSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SnapshotPlayerAggregates_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DiscussionComments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SourceId = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    ParentSourceId = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LikeCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscussionComments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiscussionComments_DiscussionThreads_PostId",
                        column: x => x.PostId,
                        principalTable: "DiscussionThreads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayerMentions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SnapshotId = table.Column<int>(type: "integer", nullable: true),
                    PlayerId = table.Column<int>(type: "integer", nullable: false),
                    CommentId = table.Column<int>(type: "integer", nullable: false),
                    RawSentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    FinalSentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    SentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    ModelSentimentScore = table.Column<double>(type: "double precision", nullable: true),
                    RuleBasedSentimentScore = table.Column<double>(type: "double precision", nullable: false),
                    FantasyAdjustment = table.Column<double>(type: "double precision", nullable: false),
                    SemanticConfidence = table.Column<double>(type: "double precision", nullable: false),
                    SentimentCategory = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SentimentAnalyzer = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SentimentContext = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: false),
                    SentimentDiagnostics = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AnalysisDisposition = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    AnalysisDispositionReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MatchedAlias = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    TargetAttributionMethod = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TargetConfidence = table.Column<double>(type: "double precision", nullable: false),
                    TargetPerspective = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Intent = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    FantasyActions = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DiscussionSignals = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    LikeCount = table.Column<int>(type: "integer", nullable: false),
                    LikeWeight = table.Column<double>(type: "double precision", nullable: false),
                    WeightedSentimentContribution = table.Column<double>(type: "double precision", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerMentions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlayerMentions_AnalysisSnapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "AnalysisSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PlayerMentions_DiscussionComments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "DiscussionComments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerMentions_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisSnapshots_Key",
                table: "AnalysisSnapshots",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisSnapshots_ProcessedAt",
                table: "AnalysisSnapshots",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisSnapshots_Season_Week",
                table: "AnalysisSnapshots",
                columns: new[] { "Season", "Week" });

            migrationBuilder.CreateIndex(
                name: "IX_DiscussionComments_CreatedAt",
                table: "DiscussionComments",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_DiscussionComments_PostId_SourceId",
                table: "DiscussionComments",
                columns: new[] { "PostId", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DiscussionThreads_CreatedAt",
                table: "DiscussionThreads",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_DiscussionThreads_SnapshotId",
                table: "DiscussionThreads",
                column: "SnapshotId");

            migrationBuilder.CreateIndex(
                name: "IX_DiscussionThreads_SnapshotId_SourceId",
                table: "DiscussionThreads",
                columns: new[] { "SnapshotId", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerAliases_PlayerId_Alias",
                table: "PlayerAliases",
                columns: new[] { "PlayerId", "Alias" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerMentions_AnalysisDisposition",
                table: "PlayerMentions",
                column: "AnalysisDisposition");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerMentions_CommentId",
                table: "PlayerMentions",
                column: "CommentId");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerMentions_CreatedAt",
                table: "PlayerMentions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerMentions_PlayerId_CommentId",
                table: "PlayerMentions",
                columns: new[] { "PlayerId", "CommentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerMentions_SnapshotId",
                table: "PlayerMentions",
                column: "SnapshotId");

            migrationBuilder.CreateIndex(
                name: "IX_Players_Name",
                table: "Players",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_Players_Team_Position",
                table: "Players",
                columns: new[] { "Team", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSnapshots_Timestamp",
                table: "PlayerSnapshots",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_SnapshotPlayerAggregates_NegativeImpact",
                table: "SnapshotPlayerAggregates",
                column: "NegativeImpact");

            migrationBuilder.CreateIndex(
                name: "IX_SnapshotPlayerAggregates_PlayerId",
                table: "SnapshotPlayerAggregates",
                column: "PlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_SnapshotPlayerAggregates_PositiveImpact",
                table: "SnapshotPlayerAggregates",
                column: "PositiveImpact");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlayerAliases");

            migrationBuilder.DropTable(
                name: "PlayerMentions");

            migrationBuilder.DropTable(
                name: "PlayerSnapshots");

            migrationBuilder.DropTable(
                name: "SnapshotPlayerAggregates");

            migrationBuilder.DropTable(
                name: "DiscussionComments");

            migrationBuilder.DropTable(
                name: "Players");

            migrationBuilder.DropTable(
                name: "DiscussionThreads");

            migrationBuilder.DropTable(
                name: "AnalysisSnapshots");
        }
    }
}
