import { notifications } from '@mantine/notifications'

export const notifyError = (e: unknown) =>
  notifications.show({ color: 'red', title: 'Error', message: e instanceof Error ? e.message : String(e) })

export const notifyOk = (message: string) => notifications.show({ color: 'green', title: 'Done', message })
