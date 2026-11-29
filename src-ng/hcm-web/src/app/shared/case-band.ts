// Maps a case status to the colour of its wristband ID (.band modifier in styles.scss):
// open/in progress/reopened → teal, on hold → amber, escalated → red, closed → grey.
export function caseBandClass(status: string | null | undefined): string {
  switch ((status ?? '').toLowerCase()) {
    case 'open':
    case 'inprogress':
    case 'reopened':
      return 'open';
    case 'onhold':
      return 'pending';
    case 'escalated':
      return 'escalated';
    case 'closed':
      return 'closed';
    default:
      return '';
  }
}
