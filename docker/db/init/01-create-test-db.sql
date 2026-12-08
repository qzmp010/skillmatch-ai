-- Executed once by the postgres entrypoint when the data volume is first initialized.
-- skillmatch      : development database (created via POSTGRES_DB)
-- skillmatch_test : integration-test database (tests refuse to run against any other name)
CREATE DATABASE skillmatch_test OWNER skillmatch;
